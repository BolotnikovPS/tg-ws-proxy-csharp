using System.Text.Json;
using TgWsProxy.Infrastructure.MtProto;
using MtProtoTL = TgWsProxy.Infrastructure.MtProto.TL;

namespace TgWsProxy.Test;

public class BotGatewayGetUpdatesTests
{
    [Fact]
    public void BuildChat_MapsPeerTypes()
    {
        var priv = BotGateway.BuildChat(new MtProtoTL.PeerUser { user_id = 111 }, null);
        Assert.Equal(111L, (long)priv!["id"]);
        Assert.Equal("private", (string)priv["type"]);

        // Форма id как в Bot API: базовый чат отрицательный (-chat_id), канал/супергруппа -100…
        var group = BotGateway.BuildChat(new MtProtoTL.PeerChat { chat_id = 222 }, null);
        Assert.Equal(-222L, (long)group!["id"]);
        Assert.Equal("group", (string)group["type"]);

        var channel = BotGateway.BuildChat(new MtProtoTL.PeerChannel { channel_id = 333 }, null);
        Assert.Equal(-1000000000000L - 333, (long)channel!["id"]);
        Assert.Equal("channel", (string)channel["type"]);

        Assert.Null(BotGateway.BuildChat(null!, null));
    }

    [Fact]
    public void BuildChat_DistinguishesSupergroupFromChannel()
    {
        var supergroup = new MtProtoTL.Channel
        {
            id = 333,
            flags = MtProtoTL.Channel.Flags.megagroup,
        };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [333] = supergroup };
        var peer = new MtProtoTL.PeerChannel { channel_id = 333 };

        var built = BotGateway.BuildChat(peer, chats);
        Assert.Equal("supergroup", (string)built!["type"]);
    }

    [Fact]
    public void BuildChat_ChannelWithoutMegagroupFlag_IsChannel()
    {
        var channel = new MtProtoTL.Channel { id = 444, flags = MtProtoTL.Channel.Flags.broadcast };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [444] = channel };
        var peer = new MtProtoTL.PeerChannel { channel_id = 444 };

        var built = BotGateway.BuildChat(peer, chats);
        Assert.Equal("channel", (string)built!["type"]);
    }

    [Fact]
    public void BuildChat_GroupCarriesTitle()
    {
        var group = new MtProtoTL.Chat { id = 555, title = "Рабочая группа" };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [555] = group };

        var built = BotGateway.BuildChat(new MtProtoTL.PeerChat { chat_id = 555 }, chats)!;

        Assert.Equal("group", (string)built["type"]);
        Assert.Equal("Рабочая группа", (string)built["title"]);
    }

    [Fact]
    public void BuildChat_ChannelCarriesTitleAndUsername()
    {
        var channel = new MtProtoTL.Channel
        {
            id = 666,
            title = "Новости",
            username = "news_channel",
            flags = MtProtoTL.Channel.Flags.broadcast | MtProtoTL.Channel.Flags.has_username,
        };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [666] = channel };

        var built = BotGateway.BuildChat(new MtProtoTL.PeerChannel { channel_id = 666 }, chats)!;

        Assert.Equal("channel", (string)built["type"]);
        Assert.Equal("Новости", (string)built["title"]);
        Assert.Equal("news_channel", (string)built["username"]);
    }

    [Fact]
    public void BuildChat_SupergroupKeepsTypeAndTitleButOmitsUsernameFlag()
    {
        var supergroup = new MtProtoTL.Channel
        {
            id = 777,
            title = "Флудилка",
            username = "chatter",
            flags = MtProtoTL.Channel.Flags.megagroup,
        };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [777] = supergroup };

        var built = BotGateway.BuildChat(new MtProtoTL.PeerChannel { channel_id = 777 }, chats)!;

        Assert.Equal("supergroup", (string)built["type"]);
        Assert.Equal("Флудилка", (string)built["title"]);

        // username без флага has_username не выставляется, даже если поле заполнено.
        Assert.False(built.ContainsKey("username"));
    }

    [Fact]
    public void BuildMessage_MapsFromAndChat()
    {
        var sender = new MtProtoTL.User
        {
            id = 22,
            flags = MtProtoTL.User.Flags.bot | MtProtoTL.User.Flags.has_first_name,
            first_name = "Alice",
        };
        var users = new Dictionary<long, MtProtoTL.User> { [22] = sender };

        var msg = new MtProtoTL.Message
        {
            id = 5,
            flags = MtProtoTL.Message.Flags.has_from_id,
            from_id = new MtProtoTL.PeerUser { user_id = 22 },
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            message = "hello",
        };

        var built = BotGateway.BuildMessage(msg, users, null);

        Assert.Equal(5, (int)built["message_id"]);
        Assert.Equal("hello", (string)built["text"]);
        Assert.Equal(1704164645L, (long)built["date"]);

        var from = (Dictionary<string, object>)built["from"];
        Assert.Equal(22L, (long)from["id"]);
        Assert.True((bool)from["is_bot"]);
        Assert.Equal("Alice", (string)from["first_name"]);

        var chat = (Dictionary<string, object>)built["chat"];
        Assert.Equal(111L, (long)chat["id"]);
        Assert.Equal("private", (string)chat["type"]);
    }

    [Fact]
    public void BuildMessage_MapsFromId_WhenSenderUnknown()
    {
        // Отправитель отсутствует в users (userEmpty → null): from должен остаться
        // с id из from_id.user_id, а не пропадать целиком.
        var msg = new MtProtoTL.Message
        {
            id = 9,
            flags = MtProtoTL.Message.Flags.has_from_id,
            from_id = new MtProtoTL.PeerUser { user_id = 999 },
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "hi",
        };

        var built = BotGateway.BuildMessage(msg, [], null);
        var from = (Dictionary<string, object>)built["from"];
        Assert.Equal(999L, (long)from["id"]);
        Assert.False((bool)from["is_bot"]);
        Assert.True(built.ContainsKey("chat"));
    }

    [Fact]
    public void BuildMessage_MapsFromPeer_WhenIncomingPrivateHasNoFromId()
    {
        // В приватном чате Telegram не шлёт from_id (избыточен с peer_id): у входящего
        // сообщения нет ни has_from_id, ни out. Отправитель тогда — peer_id.user_id,
        // и from.id обязан присутствовать, как в настоящем Bot API.
        var msg = new MtProtoTL.Message
        {
            id = 10,
            flags = 0,
            peer_id = new MtProtoTL.PeerUser { user_id = 999 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "hi",
        };

        var built = BotGateway.BuildMessage(msg, [], null);
        var from = (Dictionary<string, object>)built["from"];
        Assert.Equal(999L, (long)from["id"]);
        Assert.False((bool)from["is_bot"]);
    }

    [Fact]
    public void BuildMessage_OmitsFrom_WhenOutgoingHasNoFromId()
    {
        // Исходящее сообщение без from_id: peer_id — это получатель, а не отправитель,
        // поэтому from из peer_id строить нельзя.
        var msg = new MtProtoTL.Message
        {
            id = 11,
            flags = MtProtoTL.Message.Flags.out_,
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "echo",
        };

        var built = BotGateway.BuildMessage(msg, [], null);
        Assert.False(built.ContainsKey("from"));
    }

    [Fact]
    public void BuildMessage_MapsSenderChat_ForChannelPost()
    {
        // Пост в канале приходит с from_id = PeerChannel: настоящий Bot API отдаёт его
        // в sender_chat, а from (пользователя) в таком сообщении нет.
        var channel = new MtProtoTL.Channel { id = 888, title = "Канал", flags = MtProtoTL.Channel.Flags.broadcast };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [888] = channel };
        var msg = new MtProtoTL.Message
        {
            id = 12,
            flags = MtProtoTL.Message.Flags.has_from_id,
            from_id = new MtProtoTL.PeerChannel { channel_id = 888 },
            peer_id = new MtProtoTL.PeerChannel { channel_id = 888 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "post",
        };

        var built = BotGateway.BuildMessage(msg, [], chats);

        Assert.False(built.ContainsKey("from"));

        var senderChat = Assert.IsType<Dictionary<string, object>>(built["sender_chat"]);
        Assert.Equal(-1000000000000L - 888, (long)senderChat["id"]);
        Assert.Equal("channel", (string)senderChat["type"]);
        Assert.Equal("Канал", (string)senderChat["title"]);
    }

    [Fact]
    public void BuildMessage_MapsSenderChat_ForAnonymousGroupAdmin()
    {
        // Сообщение от анонимного админа группы: from_id = PeerChat, peer_id — сама группа.
        var group = new MtProtoTL.Chat { id = 999, title = "Группа" };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [999] = group };
        var msg = new MtProtoTL.Message
        {
            id = 13,
            flags = MtProtoTL.Message.Flags.has_from_id,
            from_id = new MtProtoTL.PeerChat { chat_id = 999 },
            peer_id = new MtProtoTL.PeerChat { chat_id = 999 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "anon",
        };

        var built = BotGateway.BuildMessage(msg, [], chats);

        Assert.False(built.ContainsKey("from"));

        var senderChat = Assert.IsType<Dictionary<string, object>>(built["sender_chat"]);
        Assert.Equal(-999L, (long)senderChat["id"]);
        Assert.Equal("group", (string)senderChat["type"]);
        Assert.Equal("Группа", (string)senderChat["title"]);
    }

    [Fact]
    public void BuildMessage_MapsAuthorSignature_FromPostAuthor()
    {
        // Подпись автора поста канала (post_author) — это Bot API author_signature.
        var msg = new MtProtoTL.Message
        {
            id = 14,
            flags = MtProtoTL.Message.Flags.has_post_author,
            post_author = "Редактор",
            peer_id = new MtProtoTL.PeerChannel { channel_id = 888 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "signed",
        };

        var built = BotGateway.BuildMessage(msg, [], null);

        Assert.Equal("Редактор", (string)built["author_signature"]);
    }

    [Fact]
    public void BuildMessage_OmitsAuthorSignature_WhenPostAuthorEmpty()
    {
        var msg = new MtProtoTL.Message
        {
            id = 15,
            flags = MtProtoTL.Message.Flags.has_post_author,
            post_author = string.Empty,
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "plain",
        };

        var built = BotGateway.BuildMessage(msg, [], null);

        Assert.False(built.ContainsKey("author_signature"));
    }

    [Fact]
    public void BuildMessage_ResolvesFromProfileFromCache_SoIsBotIsTrue()
    {
        // Профиль отправителя может не попасть в users конкретного апдейта (например, пришёл
        // в предыдущем). Тогда is_bot обязан браться из кэша _userProfile, иначе бот выглядит
        // человеком. Кэш наполняется через BuildUpdates.
        var bot = new MtProtoTL.User
        {
            id = 424242,
            flags = MtProtoTL.User.Flags.bot | MtProtoTL.User.Flags.has_first_name,
            first_name = "EchoBot",
        };
        var seed = new MtProtoTL.Message
        {
            id = 16,
            flags = MtProtoTL.Message.Flags.has_from_id,
            from_id = new MtProtoTL.PeerUser { user_id = 424242 },
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "seed",
        };
        BotGateway.BuildUpdates([seed], new Dictionary<long, MtProtoTL.User> { [424242] = bot }, null);

        // Тот же отправитель, но без users в этом апдейте — профиль должен прийти из кэша.
        var msg = new MtProtoTL.Message
        {
            id = 17,
            flags = MtProtoTL.Message.Flags.has_from_id,
            from_id = new MtProtoTL.PeerUser { user_id = 424242 },
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "later",
        };

        var built = BotGateway.BuildMessage(msg, [], null);

        var from = Assert.IsType<Dictionary<string, object>>(built["from"]);
        Assert.Equal(424242L, (long)from["id"]);
        Assert.True((bool)from["is_bot"]);
        Assert.Equal("EchoBot", (string)from["first_name"]);
    }

    [Fact]
    public void BuildUpdates_SkipsEmpty_AndKeepsMessageOrder()
    {
        var m2 = new MtProtoTL.Message { id = 2, date = DateTime.UnixEpoch, message = "two", peer_id = null };
        var m5 = new MtProtoTL.Message { id = 5, date = DateTime.UnixEpoch, message = "five", peer_id = null };
        var empty = new MtProtoTL.MessageEmpty { id = 1 };

        var result = BotGateway.BuildUpdates([m5, empty, m2], [], null);

        // update_id присваивает очередь, поэтому BuildUpdates отдаёт только полезную нагрузку
        // и сохраняет порядок прихода из updates.difference.
        Assert.Equal(2, result.Count);
        Assert.False(result[0].ContainsKey("update_id"));

        Assert.Equal("five", (string)((Dictionary<string, object>)result[0]["message"])["text"]);
        Assert.Equal("two", (string)((Dictionary<string, object>)result[1]["message"])["text"]);
    }

    [Fact]
    public void BuildUpdates_SkipsOwnOutgoingMessages()
    {
        // Собственные исходящие сообщения бота (флаг out_) не должны приходить в getUpdates:
        // иначе from.id == id бота и эхо-бот зацикливается на самом себе.
        var incoming = new MtProtoTL.Message { id = 1, date = DateTime.UnixEpoch, message = "in", peer_id = null };
        var outgoing = new MtProtoTL.Message
        {
            id = 2,
            date = DateTime.UnixEpoch,
            message = "echo",
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            flags = MtProtoTL.Message.Flags.out_,
        };

        var result = BotGateway.BuildUpdates([outgoing, incoming], [], null);

        Assert.Single(result);
        Assert.Equal("in", (string)((Dictionary<string, object>)result[0]["message"])["text"]);
    }

    [Fact]
    public void BuildPushedList_SkipsOwnOutgoingMessages()
    {
        var incoming = new MtProtoTL.UpdateNewMessage
        {
            message = new MtProtoTL.Message { id = 1, date = DateTime.UnixEpoch, message = "in", peer_id = null },
        };
        var outgoing = new MtProtoTL.UpdateNewMessage
        {
            message = new MtProtoTL.Message
            {
                id = 2,
                date = DateTime.UnixEpoch,
                message = "echo",
                peer_id = new MtProtoTL.PeerUser { user_id = 111 },
                flags = MtProtoTL.Message.Flags.out_,
            },
        };

        var result = BotGateway.BuildPushedList([outgoing, incoming], [], null);

        Assert.Single(result);
        Assert.Equal("in", (string)((Dictionary<string, object>)result[0]["message"])["text"]);
    }

    [Fact]
    public void ReadIntArg_ParsesJsonStringAndInt()
    {
        Assert.Equal(0L, BotGateway.ReadIntArg(new Dictionary<string, object>(), "x", 0));

        var json = new Dictionary<string, object> { ["limit"] = JsonSerializer.SerializeToElement(42) };
        Assert.Equal(42L, BotGateway.ReadIntArg(json, "limit", 0));

        // JSON-строка "153797471" (chat_id строкой) десериализуется в JsonElement ValueKind.String,
        // а не в string — ReadIntArg обязан её разобрать, иначе getChat/sendMessage со строковым
        // chat_id получают 400 "chat_id is required".
        var jsonStr = new Dictionary<string, object> { ["chat_id"] = JsonSerializer.SerializeToElement("153797471") };
        Assert.Equal(153797471L, BotGateway.ReadIntArg(jsonStr, "chat_id", 0));

        var str = new Dictionary<string, object> { ["offset"] = "7" };
        Assert.Equal(7L, BotGateway.ReadIntArg(str, "offset", 0));

        var i = new Dictionary<string, object> { ["limit"] = 9 };
        Assert.Equal(9L, BotGateway.ReadIntArg(i, "limit", 0));

        var junk = new Dictionary<string, object> { ["limit"] = "not-a-number" };
        Assert.Equal(100L, BotGateway.ReadIntArg(junk, "limit", 100));
    }

    [Fact]
    public void BuildMessage_MapsPhotoAndCaption()
    {
        var photo = new MtProtoTL.Photo
        {
            id = 0x1122334455667788,
            access_hash = 0x0123456789ABCDEF,
            dc_id = 2,
            file_reference = [1, 2, 3, 4],
            date = DateTime.UnixEpoch,
            sizes =
            [
                new MtProtoTL.PhotoSize { type = "m", w = 320, h = 240, size = 12345 },
                new MtProtoTL.PhotoSize { type = "x", w = 1280, h = 960, size = 98765 },
            ],
        };
        var msg = new MtProtoTL.Message
        {
            id = 7,
            flags = MtProtoTL.Message.Flags.has_media,
            media = new MtProtoTL.MessageMediaPhoto
            {
                flags = MtProtoTL.MessageMediaPhoto.Flags.has_photo,
                photo = photo,
            },
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            message = "a caption",
        };

        var built = BotGateway.BuildMessage(msg, [], null);

        Assert.False(built.ContainsKey("text"));
        Assert.Equal("a caption", (string)built["caption"]);

        // Каждый PhotoSize даёт отдельную запись: Bot API отдаёт массив размеров,
        // и file_id кодирует thumb_size — без него upload.getFile возвращает FILE_REFERENCE_EXPIRED.
        var sizes = (Dictionary<string, object>[])built["photo"];
        Assert.Equal(2, sizes.Length);

        Assert.Equal("m", BotGateway.DecodePhotoLocation((string)sizes[0]["file_id"]).ThumbSize);
        Assert.Equal(320, (int)sizes[0]["width"]);
        Assert.Equal(240, (int)sizes[0]["height"]);
        Assert.Equal(12345, (int)sizes[0]["file_size"]);

        Assert.Equal("x", BotGateway.DecodePhotoLocation((string)sizes[1]["file_id"]).ThumbSize);
        Assert.Equal(1280, (int)sizes[1]["width"]);
        Assert.Equal(960, (int)sizes[1]["height"]);
        Assert.Equal(98765, (int)sizes[1]["file_size"]);

        var decoded = BotGateway.DecodeInputPhoto((string)sizes[1]["file_id"]);
        Assert.Equal(photo.id, decoded.id);
        Assert.Equal(photo.access_hash, decoded.access_hash);
        Assert.Equal(photo.file_reference, decoded.file_reference);

        // file_unique_id общий: он зависит только от id фото, а не от размера.
        Assert.Equal(
            (string)sizes[0]["file_unique_id"],
            (string)sizes[1]["file_unique_id"]);
    }

    [Fact]
    public void BuildMessage_MapsDocument()
    {
        var doc = new MtProtoTL.Document
        {
            id = 0x0F0E0D0C0B0A0908,
            access_hash = 0x08090A0B0C0D0E0F,
            dc_id = 4,
            file_reference = [9, 8, 7],
            date = DateTime.UnixEpoch,
            mime_type = "application/pdf",
            size = 24680,
            attributes = [new MtProtoTL.DocumentAttributeFilename { file_name = "report.pdf" }],
        };
        var msg = new MtProtoTL.Message
        {
            id = 8,
            flags = MtProtoTL.Message.Flags.has_media,
            media = new MtProtoTL.MessageMediaDocument
            {
                flags = MtProtoTL.MessageMediaDocument.Flags.has_document,
                document = doc,
            },
            peer_id = new MtProtoTL.PeerUser { user_id = 111 },
            date = new DateTime(2024, 1, 2, 0, 0, 0, DateTimeKind.Utc),
        };

        var built = BotGateway.BuildMessage(msg, [], null);

        Assert.False(built.ContainsKey("caption"));

        var d = (Dictionary<string, object>)built["document"];
        Assert.Equal("application/pdf", (string)d["mime_type"]);
        Assert.Equal("report.pdf", (string)d["file_name"]);
        Assert.Equal(24680L, (long)d["file_size"]);

        var decoded = BotGateway.DecodeInputDocument((string)d["file_id"]);
        Assert.Equal(doc.id, decoded.id);
        Assert.Equal(doc.access_hash, decoded.access_hash);
        Assert.Equal(doc.file_reference, decoded.file_reference);
    }
}
