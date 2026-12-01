#nullable disable
using System.Globalization;
using TgWsProxy.Infrastructure.MtProto.TL;
using static TgWsProxy.Domain.AppConstants.BotApi;

namespace TgWsProxy.Infrastructure.MtProto;

/// <summary>Преобразование TL-объектов в JSON Bot API: сообщения, чаты, медиа, forwarded/edit-варианты.</summary>
public sealed partial class BotGateway
{
    internal static Dictionary<string, object> BuildMessage(
        Message m,
        Dictionary<long, User> users,
        Dictionary<long, ChatBase> chats)
    {
        var message = new Dictionary<string, object>
        {
            ["message_id"] = m.id,
            ["date"] = new DateTimeOffset(m.date.ToUniversalTime()).ToUnixTimeSeconds(),
        };

        // Превью ссылки (MessageMediaWebPage) — не медиа: сообщение остаётся текстовым, и Bot API
        // отдаёт text/entities. Раньше такое сообщение уезжало как caption/caption_entities,
        // из-за чего клиент показывал текст ссылки подписью к «медиа».
        var hasMedia = m.flags.HasFlag(Message.Flags.has_media) && m.media is not (null or MessageMediaWebPage);

        if (!string.IsNullOrEmpty(m.message))
        {
            // У медиа-сообщений m.message — это подпись (caption), у обычных — текст.
            if (hasMedia)
            {
                message["caption"] = m.message;
            }
            else
            {
                message["text"] = m.message;
            }
        }

        // Rich-сообщение (Bot API 10.1+): текстового тела у него нет, содержимое лежит в
        // Message.rich_message как дерево page-блоков. Без этого апдейт приходил пустым
        // сообщением (ни text, ни медиа), поэтому блоки «сплющиваются» в простой текст:
        // форматирование теряется, но клиент видит контент.
        if (!hasMedia && !message.ContainsKey("text") && m.rich_message is { blocks.Length: > 0 } richMessage)
        {
            var richText = RenderRichBlocks(richMessage.blocks);
            if (richText.Length > 0)
            {
                message["text"] = richText;
            }
        }

        if (hasMedia)
        {
            switch (m.media)
            {
                case MessageMediaPhoto { photo: Photo photo }:
                    message["photo"] = BuildPhotoSizes(photo);
                    break;
                case MessageMediaDocument { document: Document doc }:
                    AppendDocumentMedia(message, doc);
                    break;
            }
        }

        // id отправителя: в общем случае лежит в from_id.user_id. Но в приватном чате Telegram
        // не шлёт from_id (он избыточен с peer_id), поэтому у входящего сообщения флаг has_from_id
        // не выставлен — тогда отправитель это peer_id (PeerUser). Сообщения «от имени чата»
        // (пост канала, анонимный админ группы) приходят с from_id = PeerChannel/PeerChat — их
        // настоящий Bot API отдаёт в sender_chat, а не в from. Настоящий Bot API всегда отдаёт
        // from.id, поэтому при неизвестном профиле даём минимальный {id, is_bot}, а не опускаем from.
        long? senderId = null;
        if (m.flags.HasFlag(Message.Flags.has_from_id))
        {
            switch (m.from_id)
            {
                case PeerUser fromUser:
                    senderId = fromUser.user_id;
                    break;
                case PeerChannel or PeerChat:
                    message["sender_chat"] = BuildChat(m.from_id, chats, users);
                    break;
            }
        }
        else if (!m.flags.HasFlag(Message.Flags.out_) && m.peer_id is PeerUser peerUser)
        {
            senderId = peerUser.user_id;
        }

        if (senderId is long sid)
        {
            // Профиль ищется сначала в словаре апдейта (там он актуален), затем в кэше _userProfile:
            // иначе ранее встреченный бот/пользователь получит ложный is_bot=false.
            User sender = null;
            if (users != null && users.TryGetValue(sid, out var senderCandidate))
            {
                sender = senderCandidate as User;
            }

            if (sender == null)
            {
                _userProfile.TryGetValue(sid, out sender);
            }

            message["from"] = sender != null
                ? BuildUser(sender)
                : new Dictionary<string, object>
                {
                    ["id"] = sid,
                    ["is_bot"] = false,
                };
        }

        // Подпись автора поста канала (или звание анонимного админа супергруппы): Bot API отдаёт
        // её в author_signature, MTProto — в Message.post_author под флагом has_post_author.
        if (m.flags.HasFlag(Message.Flags.has_post_author) && !string.IsNullOrEmpty(m.post_author))
        {
            message["author_signature"] = m.post_author;
        }

        var chat = BuildChat(m.peer_id, chats, users);
        if (chat != null)
        {
            message["chat"] = chat;
        }

        if (!string.IsNullOrEmpty(m.message) && m.flags.HasFlag(Message.Flags.has_entities) && m.entities is { Length: > 0 })
        {
            var entities = BuildEntities(m.entities, users);
            if (entities.Count > 0)
            {
                message[hasMedia ? "caption_entities" : "entities"] = entities;
            }
        }

        // Превью ссылки в текстовом сообщении Bot API отдаёт в link_preview_options
        // (не в entities), поэтому заполняем его отдельно от caption/media.
        if (!hasMedia && m.media is MessageMediaWebPage linkPreview)
        {
            message["link_preview_options"] = linkPreview.webpage is WebPage page && !string.IsNullOrEmpty(page.url)
                ? new Dictionary<string, object> { ["is_disabled"] = false, ["url"] = page.url }
                : new Dictionary<string, object> { ["is_disabled"] = true };
        }

        if (m.flags.HasFlag(Message.Flags.has_reply_to) && m.reply_to is MessageReplyHeader reply)
        {
            AppendReplyInfo(message, m.peer_id, reply, users, chats);
        }

        if (m.flags.HasFlag(Message.Flags.has_fwd_from) && m.fwd_from is MessageFwdHeader fwd)
        {
            var origin = BuildForwardOrigin(fwd, users, chats);
            if (origin != null)
            {
                message["forward_origin"] = origin;
            }
        }

        if (m.flags.HasFlag(Message.Flags.has_edit_date))
        {
            message["edit_date"] = new DateTimeOffset(m.edit_date.ToUniversalTime()).ToUnixTimeSeconds();
        }

        if (m.flags.HasFlag(Message.Flags.has_views))
        {
            message["views"] = m.views;
        }

        // Сообщение сгенерировано inline-ботом: Bot API отдаёт этого бота в via_bot.
        // Профиль ищется как для from (сначала словарь апдейта, затем кэш); не найден —
        // минимальный {id, is_bot: true}, потому что via_bot_id всегда принадлежит боту.
        if (m.flags.HasFlag(Message.Flags.has_via_bot_id) && m.via_bot_id != 0)
        {
            User viaBot = null;
            if (users != null && users.TryGetValue(m.via_bot_id, out var viaCandidate))
            {
                viaBot = viaCandidate as User;
            }

            if (viaBot == null)
            {
                _userProfile.TryGetValue(m.via_bot_id, out viaBot);
            }

            message["via_bot"] = viaBot != null
                ? BuildUser(viaBot)
                : new Dictionary<string, object>
                {
                    ["id"] = m.via_bot_id,
                    ["is_bot"] = true,
                };
        }

        // Защита контента (нельзя пересылать/сохранять медиа): MTProto Message.noforwards.
        if (m.flags.HasFlag(Message.Flags.noforwards))
        {
            message["has_protected_content"] = true;
        }

        // Альбом (media group): grouped_id — общий идентификатор нескольких сообщений,
        // отправленных одним sendMediaGroup. В Bot API это строка media_group_id, по ней
        // клиент собирает альбом; без неё элементы приходят как отдельные сообщения.
        if (m.flags.HasFlag(Message.Flags.has_grouped_id) && m.grouped_id != 0)
        {
            message["media_group_id"] = m.grouped_id.ToString(CultureInfo.InvariantCulture);
        }

        // Inline-клавиатура, прикреплённая к сообщению: Bot API отдаёт её в Message.reply_markup.
        // Без этого клиент, получивший апдейт, не видит кнопок у собственных отправленных сообщений.
        if (m.flags.HasFlag(Message.Flags.has_reply_markup) && m.reply_markup is ReplyInlineMarkup inlineMarkup)
        {
            message["reply_markup"] = BuildInlineMarkupJson(inlineMarkup);
        }

        return message;
    }

    /// <summary>
    /// Переносит <c>MessageReplyHeader</c> в поля Bot API: <c>reply_to_message</c>,
    /// <c>message_thread_id</c>, <c>is_topic_message</c>, <c>quote</c>.
    /// Текст цитируемого сообщения в шлюзе отсутствует — <c>reply_to_message</c> отдаётся
    /// минимальной заглушкой (message_id + chat), без text/caption: подтягивать его
    /// отдельным <c>messages.getMessages</c> на каждый апдейт слишком дорого.
    /// </summary>
    private static void AppendReplyInfo(
        Dictionary<string, object> message,
        Peer peer,
        MessageReplyHeader reply,
        Dictionary<long, User> users,
        Dictionary<long, ChatBase> chats)
    {
        if (reply.flags.HasFlag(MessageReplyHeader.Flags.has_reply_to_msg_id) && reply.reply_to_msg_id > 0)
        {
            var stub = new Dictionary<string, object>
            {
                ["message_id"] = reply.reply_to_msg_id,
                ["date"] = 0L,
            };

            // Ответ в discussion-треде может указывать на другой чат (reply_to_peer_id).
            var replyChat = BuildChat(
                reply.flags.HasFlag(MessageReplyHeader.Flags.has_reply_to_peer_id) ? reply.reply_to_peer_id : peer,
                chats, users);
            if (replyChat != null)
            {
                stub["chat"] = replyChat;
            }

            message["reply_to_message"] = stub;
            // Устаревшее, но ещё используемое клиентами поле — дублируем для совместимости.
            message["reply_to_message_id"] = reply.reply_to_msg_id;
        }

        if (reply.flags.HasFlag(MessageReplyHeader.Flags.has_reply_to_top_id) && reply.reply_to_top_id > 0)
        {
            message["message_thread_id"] = reply.reply_to_top_id;
        }

        if (reply.flags.HasFlag(MessageReplyHeader.Flags.forum_topic) || reply.reply_to_top_id > 0)
        {
            message["is_topic_message"] = true;
        }

        if (reply.flags.HasFlag(MessageReplyHeader.Flags.has_quote_text) && !string.IsNullOrEmpty(reply.quote_text))
        {
            var quote = new Dictionary<string, object> { ["text"] = reply.quote_text };

            if (reply.flags.HasFlag(MessageReplyHeader.Flags.has_quote_entities) && reply.quote_entities is { Length: > 0 })
            {
                var quoteEntities = BuildEntities(reply.quote_entities, users);
                if (quoteEntities.Count > 0)
                {
                    quote["entities"] = quoteEntities;
                }
            }

            if (reply.flags.HasFlag(MessageReplyHeader.Flags.has_quote_offset))
            {
                quote["position"] = reply.quote_offset;
            }

            message["quote"] = quote;
        }
    }

    /// <summary>
    /// Собирает Bot API <c>forward_origin</c> из <c>MessageFwdHeader</c>. Отдаются только
    /// восстановимые без дополнительных запросов варианты: user / hidden_user / chat / channel.
    /// При включённой приватности форварда сервер присылает лишь имя автора — это hidden_user.
    /// </summary>
    private static Dictionary<string, object> BuildForwardOrigin(
        MessageFwdHeader fwd,
        Dictionary<long, User> users,
        Dictionary<long, ChatBase> chats)
    {
        var date = new DateTimeOffset(fwd.date.ToUniversalTime()).ToUnixTimeSeconds();

        if (fwd.flags.HasFlag(MessageFwdHeader.Flags.has_from_name) && !string.IsNullOrEmpty(fwd.from_name))
        {
            return new Dictionary<string, object>
            {
                ["type"] = "hidden_user",
                ["date"] = date,
                ["sender_user_name"] = fwd.from_name,
            };
        }

        if (!fwd.flags.HasFlag(MessageFwdHeader.Flags.has_from_id))
        {
            return null;
        }

        switch (fwd.from_id)
        {
            case PeerUser peerUser when users != null
                                          && users.TryGetValue(peerUser.user_id, out var sender)
                                          && sender != null:
                return new Dictionary<string, object>
                {
                    ["type"] = "user",
                    ["date"] = date,
                    ["sender_user"] = BuildUser(sender),
                };

            case PeerChannel peerChannel when chats != null
                                               && chats.TryGetValue(peerChannel.channel_id, out var channel)
                                               && channel != null:
                var channelOrigin = new Dictionary<string, object>
                {
                    ["type"] = "channel",
                    ["date"] = date,
                    ["chat"] = BuildChat(fwd.from_id, chats)!,
                };
                if (fwd.flags.HasFlag(MessageFwdHeader.Flags.has_channel_post))
                {
                    channelOrigin["message_id"] = fwd.channel_post;
                }

                return channelOrigin;

            case PeerChat peerChat when chats != null
                                        && chats.TryGetValue(peerChat.chat_id, out var chat)
                                        && chat != null:
                return new Dictionary<string, object>
                {
                    ["type"] = "chat",
                    ["date"] = date,
                    ["sender_chat"] = BuildChat(fwd.from_id, chats)!,
                };
        }

        return null;
    }

    /// <summary>
    /// Конвертирует MTProto <c>MessageEntity[]</c> в Bot API <c>entities</c>. Смещения переносятся
    /// как есть: и MTProto, и Bot API считают их в UTF-16 code units.
    /// Без Bot API-аналога (unknown, formatted_date, diff_*) сущности пропускаются.
    /// </summary>
    internal static List<Dictionary<string, object>> BuildEntities(
        MessageEntity[] entities,
        Dictionary<long, User> users)
    {
        var list = new List<Dictionary<string, object>>(entities.Length);
        foreach (var e in entities)
        {
            var item = new Dictionary<string, object>
            {
                ["offset"] = e.offset,
                ["length"] = e.length,
            };

            switch (e)
            {
                case MessageEntityBold: item["type"] = "bold"; break;
                case MessageEntityItalic: item["type"] = "italic"; break;
                case MessageEntityUnderline: item["type"] = "underline"; break;
                case MessageEntityStrike: item["type"] = "strikethrough"; break;
                case MessageEntitySpoiler: item["type"] = "spoiler"; break;
                case MessageEntityBlockquote: item["type"] = "blockquote"; break;
                case MessageEntityCode: item["type"] = "code"; break;
                case MessageEntityPre pre:
                    item["type"] = "pre";
                    if (!string.IsNullOrEmpty(pre.language))
                    {
                        item["language"] = pre.language;
                    }

                    break;
                case MessageEntityTextUrl textUrl:
                    item["type"] = "text_link";
                    item["url"] = textUrl.url;
                    break;
                case MessageEntityUrl: item["type"] = "url"; break;
                case MessageEntityEmail: item["type"] = "email"; break;
                case MessageEntityPhone: item["type"] = "phone"; break;
                case MessageEntityBankCard: item["type"] = "bank_card_number"; break;
                case MessageEntityMention: item["type"] = "mention"; break;
                case MessageEntityHashtag: item["type"] = "hashtag"; break;
                case MessageEntityCashtag: item["type"] = "cashtag"; break;
                case MessageEntityBotCommand: item["type"] = "bot_command"; break;
                case MessageEntityMentionName mentionName:
                    // Bot API требует здесь объект user, поэтому без разрешимого User сущность не отдаём.
                    // ReadTLDictionary кладёт null вместо userEmpty, так что одной TryGetValue мало.
                    if (users == null || !users.TryGetValue(mentionName.user_id, out var mentionedUser) || mentionedUser == null)
                    {
                        continue;
                    }

                    item["type"] = "text_mention";
                    item["user"] = BuildUser(mentionedUser);
                    break;
                case MessageEntityCustomEmoji customEmoji:
                    item["type"] = "custom_emoji";
                    item["custom_emoji_id"] = customEmoji.document_id;
                    break;
                default:
                    continue;
            }

            list.Add(item);
        }

        return list;
    }

    /// <summary>Bot API chat {id, type} по типу пира; channel различает supergroup по megagroup-флагу, для групп/каналов добавляется title/username.</summary>
    internal static Dictionary<string, object> BuildChat(
        Peer peer,
        IReadOnlyDictionary<long, ChatBase> chats,
        IReadOnlyDictionary<long, User> users = null)
    {
        switch (peer)
        {
            case PeerUser pu:
                var privateChat = new Dictionary<string, object> { ["id"] = pu.user_id, ["type"] = "private" };

                // Настоящий Bot API отдаёт в Chat приватного диалога профиль собеседника
                // (first_name/last_name/username), а не только {id, type}. Профиль лежит в users —
                // том же словаре, откуда берётся from, поэтому заполняем его здесь.
                if (users != null && users.TryGetValue(pu.user_id, out var puUser) && puUser is User u)
                {
                    var profile = BuildUser(u);
                    foreach (var field in new[] { "first_name", "last_name", "username" })
                    {
                        if (profile.TryGetValue(field, out var value))
                        {
                            privateChat[field] = value;
                        }
                    }
                }

                return privateChat;
            case PeerChat pc:
                // Bot API id базового чата отрицательный (-chat_id), чтобы round-trip работал:
                // id из апдейта принимается назад как chat_id и резолвится в тот же чат (REQ-TB-24).
                var groupChat = new Dictionary<string, object> { ["id"] = -pc.chat_id, ["type"] = "group" };

                // Настоящий Bot API всегда отдаёт title группы: без него бот не может назвать
                // чат, из которого пришло сообщение. Заголовок уже лежит в chats (Chat.title
                // обязателен в схеме layer 229), поэтому отдельных запросов не нужно.
                if (chats != null && chats.TryGetValue(pc.chat_id, out var group) && !string.IsNullOrEmpty(group?.Title))
                {
                    groupChat["title"] = group.Title;
                }

                return groupChat;
            case PeerChannel pch:
                var type = "channel";
                Channel channel = null;
                if (chats != null && chats.TryGetValue(pch.channel_id, out var c) && c is Channel ch)
                {
                    RememberChannelAccessHash(ch);
                    channel = ch;
                    if (ch.flags.HasFlag(Channel.Flags.megagroup))
                    {
                        type = "supergroup";
                    }
                }

                // Bot API id канала/супергруппы — -100… (та же форма, что у getChat): значение из
                // апдейта принимается назад как chat_id и резолвится в тот же канал (REQ-TB-24).
                var channelChat = new Dictionary<string, object>
                {
                    ["id"] = -1000000000000L - pch.channel_id,
                    ["type"] = type,
                };

                // title обязателен и для канала, и для супергруппы; username отдаётся только
                // при выставленном флаге has_username (публичная ссылка может отсутствовать).
                if (channel != null)
                {
                    if (!string.IsNullOrEmpty(channel.Title))
                    {
                        channelChat["title"] = channel.Title;
                    }

                    if (channel.flags.HasFlag(Channel.Flags.has_username) && !string.IsNullOrEmpty(channel.username))
                    {
                        channelChat["username"] = channel.username;
                    }
                }

                return channelChat;
            default:
                return null;
        }
    }

    /// <summary>
    /// Bot API photo: массив размеров — по записи на каждый <see cref="PhotoSize"/>, как в настоящем Bot API
    /// (у каждого размера свой file_id, т.к. внутрь зашит thumb_size).
    /// Скачиваемые размеры: classic <see cref="PhotoSize"/> и <see cref="PhotoSizeProgressive"/>;
    /// stripped/cached/empty размеры скачать нельзя, они пропускаются.
    /// </summary>
    internal static Dictionary<string, object>[] BuildPhotoSizes(Photo photo)
    {
        if (photo == null)
        {
            return [];
        }

        var uniqueId = BuildFileUniqueId(2, photo.id);
        var result = new List<Dictionary<string, object>>();

        if (photo.sizes != null)
        {
            foreach (var s in photo.sizes)
            {
                string type;
                int width, height, fileSize;
                switch (s)
                {
                    case PhotoSize ps when !string.IsNullOrEmpty(ps.type):
                        type = ps.type;
                        width = ps.w;
                        height = ps.h;
                        fileSize = ps.size;
                        break;
                    case PhotoSizeProgressive psp when !string.IsNullOrEmpty(psp.type):
                        type = psp.type;
                        width = psp.w;
                        height = psp.h;
                        fileSize = psp.sizes is { Length: > 0 } progressive ? progressive[^1] : 0;
                        break;
                    default:
                        continue;
                }

                result.Add(new Dictionary<string, object>
                {
                    ["file_id"] = EncodeInputPhoto(photo.id, photo.access_hash, photo.dc_id, photo.file_reference, type),
                    ["file_unique_id"] = uniqueId,
                    ["width"] = width,
                    ["height"] = height,
                    ["file_size"] = fileSize,
                });
            }
        }

        if (result.Count == 0)
        {
            // Пригодных размеров не нашлось (редкий случай): отдаём file_id без thumb_size.
            result.Add(new Dictionary<string, object>
            {
                ["file_id"] = EncodeInputPhoto(photo.id, photo.access_hash, photo.dc_id, photo.file_reference, string.Empty),
                ["file_unique_id"] = uniqueId,
            });
        }

        return [.. result];
    }

    /// <summary>Bot API document: file_id/file_unique_id/mime_type/file_size (+ file_name из атрибутов).</summary>
    internal static Dictionary<string, object> BuildDocument(Document doc)
    {
        var result = new Dictionary<string, object>
        {
            ["file_id"] = EncodeInputDocument(doc.id, doc.access_hash, doc.dc_id, doc.file_reference),
            ["file_unique_id"] = BuildFileUniqueId(5, doc.id),
            ["mime_type"] = doc.mime_type ?? string.Empty,
            ["file_size"] = doc.size,
        };

        if (doc.attributes != null)
        {
            foreach (var a in doc.attributes)
            {
                if (a is DocumentAttributeFilename fna && !string.IsNullOrEmpty(fna.file_name))
                {
                    result["file_name"] = fna.file_name;
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Кладёт в <paramref name="message"/> объект медиа, соответствующий типу документа Bot API.
    /// В MTProto любое не-фото медиа — это <c>MessageMediaDocument</c>, а его вид различается
    /// только по <see cref="Document.attributes"/> (video/animation/audio/voice/video_note/sticker).
    /// Без этого видео/голосовые/стикеры отдавались бы как <c>document</c>.
    /// </summary>
    internal static void AppendDocumentMedia(Dictionary<string, object> message, Document doc)
    {
        var fileId = EncodeInputDocument(doc.id, doc.access_hash, doc.dc_id, doc.file_reference);
        var uniqueId = BuildFileUniqueId(5, doc.id);
        var mimeType = doc.mime_type ?? string.Empty;
        var fileSize = doc.size;

        string fileName = null;
        int? width = null;
        int? height = null;
        if (doc.attributes != null)
        {
            foreach (var a in doc.attributes)
            {
                switch (a)
                {
                    case DocumentAttributeFilename fna when !string.IsNullOrEmpty(fna.file_name):
                        fileName = fna.file_name;
                        break;
                    case DocumentAttributeImageSize isz:
                        width = isz.w;
                        height = isz.h;
                        break;
                }
            }
        }

        var attributes = doc.attributes ?? [];
        foreach (var a in attributes)
        {
            switch (a)
            {
                case DocumentAttributeSticker sticker:
                    message["sticker"] = BuildSticker(fileId, uniqueId, fileSize, mimeType, sticker, width, height);
                    return;
                case DocumentAttributeCustomEmoji emoji:
                    message["sticker"] = BuildSticker(fileId, uniqueId, fileSize, mimeType, emoji, width, height, customEmoji: true);
                    return;
                case DocumentAttributeVideo video when video.flags.HasFlag(DocumentAttributeVideo.Flags.round_message):
                    message["video_note"] = new Dictionary<string, object>
                    {
                        ["file_id"] = fileId,
                        ["file_unique_id"] = uniqueId,
                        ["length"] = video.w,
                        ["duration"] = (int)Math.Round(video.duration, MidpointRounding.AwayFromZero),
                        ["file_size"] = fileSize,
                    };
                    return;
                case DocumentAttributeVideo video:
                    var v = new Dictionary<string, object>
                    {
                        ["file_id"] = fileId,
                        ["file_unique_id"] = uniqueId,
                        ["width"] = video.w,
                        ["height"] = video.h,
                        ["duration"] = (int)Math.Round(video.duration, MidpointRounding.AwayFromZero),
                        ["mime_type"] = mimeType,
                        ["file_size"] = fileSize,
                    };
                    if (fileName != null)
                    {
                        v["file_name"] = fileName;
                    }

                    message["video"] = v;
                    return;
                case DocumentAttributeAnimated:
                    var animation = new Dictionary<string, object>
                    {
                        ["file_id"] = fileId,
                        ["file_unique_id"] = uniqueId,
                        ["mime_type"] = mimeType,
                        ["file_size"] = fileSize,
                    };
                    if (width is int aw)
                    {
                        animation["width"] = aw;
                        animation["height"] = height;
                    }

                    if (fileName != null)
                    {
                        animation["file_name"] = fileName;
                    }

                    message["animation"] = animation;
                    return;
                case DocumentAttributeAudio audio when audio.flags.HasFlag(DocumentAttributeAudio.Flags.voice):
                    message["voice"] = new Dictionary<string, object>
                    {
                        ["file_id"] = fileId,
                        ["file_unique_id"] = uniqueId,
                        ["duration"] = audio.duration,
                        ["mime_type"] = mimeType,
                        ["file_size"] = fileSize,
                    };
                    return;
                case DocumentAttributeAudio audio:
                    var aud = new Dictionary<string, object>
                    {
                        ["file_id"] = fileId,
                        ["file_unique_id"] = uniqueId,
                        ["duration"] = audio.duration,
                        ["mime_type"] = mimeType,
                        ["file_size"] = fileSize,
                    };
                    if (audio.flags.HasFlag(DocumentAttributeAudio.Flags.has_performer))
                    {
                        aud["performer"] = audio.performer;
                    }

                    if (audio.flags.HasFlag(DocumentAttributeAudio.Flags.has_title))
                    {
                        aud["title"] = audio.title;
                    }

                    if (fileName != null)
                    {
                        aud["file_name"] = fileName;
                    }

                    message["audio"] = aud;
                    return;
            }
        }

        // Нет определяющего атрибута (или неизвестный вид) — обычный документ.
        message["document"] = BuildDocument(doc);
    }

    /// <summary>Собирает Bot API <c>Sticker</c> из <see cref="DocumentAttributeSticker"/> или <see cref="DocumentAttributeCustomEmoji"/>.</summary>
    private static Dictionary<string, object> BuildSticker(
        string fileId,
        string uniqueId,
        long fileSize,
        string mimeType,
        object attr,
        int? width,
        int? height,
        bool customEmoji = false)
    {
        var sticker = new Dictionary<string, object>
        {
            ["file_id"] = fileId,
            ["file_unique_id"] = uniqueId,
            ["is_animated"] = mimeType == "application/x-tgsticker",
            ["is_video"] = mimeType == "video/webm",
            ["file_size"] = fileSize,
        };

        if (width is int w)
        {
            sticker["width"] = w;
            sticker["height"] = height;
        }

        string alt = null;
        bool mask = false;
        if (attr is DocumentAttributeSticker s)
        {
            alt = s.alt;
            mask = s.flags.HasFlag(DocumentAttributeSticker.Flags.mask);
        }
        else if (attr is DocumentAttributeCustomEmoji e)
        {
            alt = e.alt;
        }

        sticker["type"] = customEmoji ? "custom_emoji" : mask ? "mask" : "regular";
        if (!string.IsNullOrEmpty(alt))
        {
            sticker["emoji"] = alt;
        }

        return sticker;
    }

    /// <summary>Извлекает отредактированное сообщение из результата messages.editMessage; null — изменений не было.</summary>
    private static Dictionary<string, object> BuildEditedMessage(UpdatesBase result, User self)
    {
        SplitUpdates(result, out var updates, out var users, out var chats);
        if (updates == null)
        {
            return null;
        }

        foreach (var u in updates)
        {
            var message = u switch
            {
                UpdateEditMessage em => em.message,
                UpdateNewMessage nm => nm.message,
                _ => null,
            };

            if (message is Message m && m.id > 0)
            {
                var d = BuildMessage(m, users, chats);
                if (self != null)
                {
                    d["from"] = BuildUser(self);
                }

                return d;
            }
        }

        return null;
    }

    /// <summary>Извлекает пересланное сообщение (UpdateNewMessage/UpdateNewChannelMessage или UpdateMessageID).</summary>
    private static Dictionary<string, object> BuildForwardedMessage(
        UpdatesBase result, InputPeer toPeer, User self)
    {
        SplitUpdates(result, out var updates, out var users, out var chats);
        if (updates != null)
        {
            foreach (var u in updates)
            {
                if (u is UpdateNewMessage nm && nm.message is Message m && m.id > 0)
                {
                    var d = BuildMessage(m, users, chats);
                    if (self != null)
                    {
                        d["from"] = BuildUser(self);
                    }

                    return d;
                }
            }

            foreach (var u in updates)
            {
                if (u is UpdateMessageID um)
                {
                    var d = BuildSimpleMessage(um.id, DateTime.UtcNow, null, self);
                    var chat = BuildSentChat(toPeer, self?.id ?? 0);
                    if (chat != null)
                    {
                        d["chat"] = chat;
                    }

                    return d;
                }
            }
        }

        throw new BotGatewayException(500, "forwardMessages returned no message update");
    }

    /// <summary>Преобразует результат sendMessage (UpdatesBase) в минимальный Bot API message.</summary>
    internal static Dictionary<string, object> BuildSentMessage(
        UpdatesBase result,
        InputPeer target,
        User self,
        string text)
    {
        switch (result)
        {
            case UpdateShortSentMessage ssm:
                {
                    var msg = BuildSimpleMessage(ssm.id, ssm.date, text, self);
                    var chat = BuildSentChat(target, self?.id ?? 0);
                    if (chat != null)
                    {
                        msg["chat"] = chat;
                    }

                    return msg;
                }
            case UpdateShortMessage m:
                {
                    var msg = BuildSimpleMessage(m.id, m.date, m.message, self);
                    msg["chat"] = BuildPrivateChat(m.user_id);
                    return msg;
                }
            case UpdateShortChatMessage m:
                {
                    var msg = BuildSimpleMessage(m.id, m.date, m.message, self);
                    // Bot API id базового чата отрицательный — та же форма, что в BuildChat.
                    msg["chat"] = new Dictionary<string, object> { ["id"] = -m.chat_id, ["type"] = "group" };
                    return msg;
                }
            case Updates u:
                return BuildSentFromUpdates(u.updates, u.users, u.chats, self)
                    ?? throw new BotGatewayException(500, "sendMessage returned no message update");
            case UpdatesCombined c:
                return BuildSentFromUpdates(c.updates, c.users, c.chats, self)
                    ?? throw new BotGatewayException(500, "sendMessage returned no message update");
            case UpdateShort s when s.update is UpdateNewMessage unm:
                return BuildSentFromUpdates([unm], null, null, self)
                    ?? throw new BotGatewayException(500, "sendMessage returned no message update");
            default:
                throw new BotGatewayException(500, $"unsupported sendMessage result type '{result?.GetType().Name}'");
        }
    }

    private static Dictionary<string, object> BuildSentFromUpdates(
        Update[] updates,
        Dictionary<long, User> users,
        Dictionary<long, ChatBase> chats,
        User self)
    {
        if (updates == null)
        {
            return null;
        }

        foreach (var u in updates)
        {
            if (u is UpdateNewMessage unm && unm.message is Message m && m.id > 0)
            {
                var d = BuildMessage(m, users, chats);
                if (self != null)
                {
                    d["from"] = BuildUser(self); // отправитель — сам бот
                }

                return d;
            }
        }
        return null;
    }

    private static Dictionary<string, object> BuildSimpleMessage(
        int id, DateTime date, string text, User self)
    {
        var msg = new Dictionary<string, object>
        {
            ["message_id"] = id,
            ["date"] = new DateTimeOffset(date.ToUniversalTime()).ToUnixTimeSeconds(),
        };
        if (!string.IsNullOrEmpty(text))
        {
            msg["text"] = text;
        }

        if (self != null)
        {
            msg["from"] = BuildUser(self);
        }

        return msg;
    }

    /// <summary>
    /// Bot API chat по InputPeer цели отправки (для sendMessage/forwardMessages). Форма <c>id</c> — как у
    /// <see cref="BuildChat"/> и <c>getChat</c>: пользователь положительный, базовый чат <c>-chat_id</c>,
    /// канал/супергруппа <c>-100…</c>. В ответе MTProto-метода профиля собеседника и названия канала нет,
    /// поэтому они берутся из кэшей, накопленных при обработке updates/результатов.
    /// </summary>
    internal static Dictionary<string, object> BuildSentChat(InputPeer target, long selfId) => target switch
    {
        InputPeerUser u => BuildPrivateChat(u.user_id),
        InputPeerChat c => new Dictionary<string, object> { ["id"] = -c.chat_id, ["type"] = "group" },
        InputPeerChannel ch => BuildSentChannelChat(ch.channel_id),
        InputPeerSelf => BuildPrivateChat(selfId),
        _ => null,
    };

    /// <summary>Bot API chat приватного диалога: {id, type: "private"} + профиль собеседника из кэша.</summary>
    private static Dictionary<string, object> BuildPrivateChat(long userId)
    {
        var chat = new Dictionary<string, object> { ["id"] = userId, ["type"] = "private" };
        if (_userProfile.TryGetValue(userId, out var user) && user != null)
        {
            AppendUserProfile(chat, user);
        }

        return chat;
    }

    /// <summary>
    /// Bot API chat канала/супергруппы из кэша сведений о канале: тип по megagroup-флагу (когда канал
    /// ещё не встречался — <c>channel</c> как наиболее безопасное значение), title и username при наличии.
    /// </summary>
    private static Dictionary<string, object> BuildSentChannelChat(long channelId)
    {
        var isMegagroup = false;
        string title = null;
        string userName = null;
        if (_channelInfo.TryGetValue(channelId, out var info))
        {
            isMegagroup = info.IsMegagroup;
            title = info.Title;
            userName = info.UserName;
        }

        var chat = new Dictionary<string, object>
        {
            ["id"] = -1000000000000L - channelId,
            ["type"] = isMegagroup ? "supergroup" : "channel",
        };
        if (!string.IsNullOrEmpty(title))
        {
            chat["title"] = title;
        }

        if (!string.IsNullOrEmpty(userName))
        {
            chat["username"] = userName;
        }

        return chat;
    }

    /// <summary>
    /// Переносит поля профиля MTProto <c>User</c> в Bot API chat приватного диалога
    /// (first_name/last_name/username). Флаги уважаются: при снятом флаге поле не появляется.
    /// </summary>
    private static void AppendUserProfile(Dictionary<string, object> chat, User user)
    {
        var flags = user.flags;
        if (flags.HasFlag(User.Flags.has_first_name))
        {
            chat["first_name"] = user.first_name;
        }

        if (flags.HasFlag(User.Flags.has_last_name))
        {
            chat["last_name"] = user.last_name;
        }

        if (flags.HasFlag(User.Flags.has_username))
        {
            chat["username"] = user.username;
        }
    }
}
