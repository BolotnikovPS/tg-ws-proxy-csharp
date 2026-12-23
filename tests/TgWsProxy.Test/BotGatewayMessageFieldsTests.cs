using TgWsProxy.Infrastructure.MtProto;
using MtProtoTL = TgWsProxy.Infrastructure.MtProto.TL;

namespace TgWsProxy.Test;

/// <summary>
/// Поля Bot API message, которые BuildMessage выводит из MessageReplyHeader и MessageFwdHeader:
/// reply_to_message, message_thread_id, is_topic_message, quote, forward_origin, edit_date, views.
/// </summary>
public class BotGatewayMessageFieldsTests
{
    private static MtProtoTL.Message NewMessage() => new()
    {
        id = 10,
        peer_id = new MtProtoTL.PeerUser { user_id = 20 },
        date = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        message = "hello",
    };

    [Fact]
    public void BuildMessage_MapsReplyToMessage()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_reply_to;
        msg.reply_to = new MtProtoTL.MessageReplyHeader
        {
            flags = MtProtoTL.MessageReplyHeader.Flags.has_reply_to_msg_id,
            reply_to_msg_id = 7,
        };

        var built = BotGateway.BuildMessage(msg, null!, null);

        var reply = Assert.IsType<Dictionary<string, object>>(built["reply_to_message"]);
        Assert.Equal(7, (int)reply["message_id"]);
        Assert.Equal(7, (int)built["reply_to_message_id"]);

        var chat = Assert.IsType<Dictionary<string, object>>(reply["chat"]);
        Assert.Equal(20L, (long)chat["id"]);
        Assert.Equal("private", (string)chat["type"]);

        // Ответ не в треде — топиковых полей быть не должно.
        Assert.False(built.ContainsKey("message_thread_id"));
        Assert.False(built.ContainsKey("is_topic_message"));
    }

    [Fact]
    public void BuildMessage_MapsTopicThread()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_reply_to;
        msg.reply_to = new MtProtoTL.MessageReplyHeader
        {
            flags = MtProtoTL.MessageReplyHeader.Flags.has_reply_to_top_id
                    | MtProtoTL.MessageReplyHeader.Flags.forum_topic,
            reply_to_top_id = 42,
        };

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.Equal(42, (int)built["message_thread_id"]);
        Assert.True((bool)built["is_topic_message"]);
        // reply_to_msg_id отсутствует — самого reply_to_message тоже быть не должно.
        Assert.False(built.ContainsKey("reply_to_message"));
    }

    [Fact]
    public void BuildMessage_MapsQuote()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_reply_to;
        msg.reply_to = new MtProtoTL.MessageReplyHeader
        {
            flags = MtProtoTL.MessageReplyHeader.Flags.has_reply_to_msg_id
                    | MtProtoTL.MessageReplyHeader.Flags.has_quote_text
                    | MtProtoTL.MessageReplyHeader.Flags.has_quote_entities
                    | MtProtoTL.MessageReplyHeader.Flags.has_quote_offset,
            reply_to_msg_id = 7,
            quote_text = "quoted",
            quote_entities = [new MtProtoTL.MessageEntityBold { offset = 0, length = 6 }],
            quote_offset = 3,
        };

        var built = BotGateway.BuildMessage(msg, null!, null);

        var quote = Assert.IsType<Dictionary<string, object>>(built["quote"]);
        Assert.Equal("quoted", (string)quote["text"]);
        Assert.Equal(3, (int)quote["position"]);

        var entities = Assert.IsType<List<Dictionary<string, object>>>(quote["entities"]);
        var bold = Assert.Single(entities);
        Assert.Equal("bold", (string)bold["type"]);
        Assert.Equal(6, (int)bold["length"]);
    }

    [Fact]
    public void BuildMessage_MapsForwardOriginFromUser()
    {
        var sender = new MtProtoTL.User
        {
            id = 77,
            flags = MtProtoTL.User.Flags.has_first_name,
            first_name = "Carol",
        };
        var users = new Dictionary<long, MtProtoTL.User> { [77] = sender };

        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_fwd_from;
        msg.fwd_from = new MtProtoTL.MessageFwdHeader
        {
            flags = MtProtoTL.MessageFwdHeader.Flags.has_from_id,
            from_id = new MtProtoTL.PeerUser { user_id = 77 },
            date = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc),
        };

        var built = BotGateway.BuildMessage(msg, users, null);

        var origin = Assert.IsType<Dictionary<string, object>>(built["forward_origin"]);
        Assert.Equal("user", (string)origin["type"]);
        Assert.Equal(
            new DateTimeOffset(new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc)).ToUnixTimeSeconds(),
            (long)origin["date"]);

        var senderUser = Assert.IsType<Dictionary<string, object>>(origin["sender_user"]);
        Assert.Equal(77L, (long)senderUser["id"]);
        Assert.Equal("Carol", (string)senderUser["first_name"]);
    }

    [Fact]
    public void BuildMessage_MapsForwardOriginHiddenUser()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_fwd_from;
        msg.fwd_from = new MtProtoTL.MessageFwdHeader
        {
            flags = MtProtoTL.MessageFwdHeader.Flags.has_from_name,
            from_name = "Anonymous",
            date = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc),
        };

        var built = BotGateway.BuildMessage(msg, null!, null);

        var origin = Assert.IsType<Dictionary<string, object>>(built["forward_origin"]);
        Assert.Equal("hidden_user", (string)origin["type"]);
        Assert.Equal("Anonymous", (string)origin["sender_user_name"]);
        Assert.False(origin.ContainsKey("sender_user"));
    }

    [Fact]
    public void BuildMessage_MapsForwardOriginFromChannel()
    {
        var channel = new MtProtoTL.Channel { id = 555, flags = MtProtoTL.Channel.Flags.broadcast };
        var chats = new Dictionary<long, MtProtoTL.ChatBase> { [555] = channel };

        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_fwd_from;
        msg.fwd_from = new MtProtoTL.MessageFwdHeader
        {
            flags = MtProtoTL.MessageFwdHeader.Flags.has_from_id
                    | MtProtoTL.MessageFwdHeader.Flags.has_channel_post,
            from_id = new MtProtoTL.PeerChannel { channel_id = 555 },
            channel_post = 900,
            date = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc),
        };

        var built = BotGateway.BuildMessage(msg, null!, chats);

        var origin = Assert.IsType<Dictionary<string, object>>(built["forward_origin"]);
        Assert.Equal("channel", (string)origin["type"]);
        Assert.Equal(900, (int)origin["message_id"]);

        var chat = Assert.IsType<Dictionary<string, object>>(origin["chat"]);
        Assert.Equal(-1000000000000L - 555, (long)chat["id"]);
        Assert.Equal("channel", (string)chat["type"]);
    }

    [Fact]
    public void BuildMessage_OmitsForwardOrigin_WhenSenderUnresolvable()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_fwd_from;
        msg.fwd_from = new MtProtoTL.MessageFwdHeader
        {
            flags = MtProtoTL.MessageFwdHeader.Flags.has_from_id,
            from_id = new MtProtoTL.PeerUser { user_id = 999 },
            date = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc),
        };

        var built = BotGateway.BuildMessage(msg, [], null);

        Assert.False(built.ContainsKey("forward_origin"));
    }

    [Fact]
    public void BuildMessage_MapsEditDateAndViews()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_edit_date | MtProtoTL.Message.Flags.has_views;
        msg.edit_date = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        msg.views = 1234;

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.Equal(
            new DateTimeOffset(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc)).ToUnixTimeSeconds(),
            (long)built["edit_date"]);
        Assert.Equal(1234, (int)built["views"]);
    }

    [Fact]
    public void BuildMessage_OmitsEditDateAndViews_WhenFlagsAbsent()
    {
        var built = BotGateway.BuildMessage(NewMessage(), null!, null);

        Assert.False(built.ContainsKey("edit_date"));
        Assert.False(built.ContainsKey("views"));
    }

    [Fact]
    public void BuildMessage_IgnoresNonHeaderReplyKind()
    {
        // Ответ на историю (messageReplyStoryHeader) не является messageReplyHeader —
        // таких полей в Bot API нет, поэтому reply_to_message не отдаём.
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_reply_to;
        msg.reply_to = new MtProtoTL.MessageReplyStoryHeader { peer = new MtProtoTL.PeerUser { user_id = 20 } };

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.False(built.ContainsKey("reply_to_message"));
        Assert.False(built.ContainsKey("message_thread_id"));
    }

    [Fact]
    public void BuildMessage_MapsMediaGroupId_FromGroupedId()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_grouped_id;
        msg.grouped_id = 5_123_456_789_012L;

        var built = BotGateway.BuildMessage(msg, null!, null);

        // Bot API отдаёт media_group_id строкой; по ней клиент склеивает альбом.
        Assert.Equal("5123456789012", Assert.IsType<string>(built["media_group_id"]));
    }

    [Fact]
    public void BuildMessage_OmitsMediaGroupId_WhenGroupedIdEmpty()
    {
        var msg = NewMessage();

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.False(built.ContainsKey("media_group_id"));
    }

    [Fact]
    public void BuildMessage_MapsHasProtectedContent_FromNoforwards()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.noforwards;

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.Equal(true, built["has_protected_content"]);
    }

    [Fact]
    public void BuildMessage_OmitsHasProtectedContent_WhenFlagAbsent()
    {
        var built = BotGateway.BuildMessage(NewMessage(), null!, null);

        Assert.False(built.ContainsKey("has_protected_content"));
    }

    [Fact]
    public void BuildMessage_MapsViaBot_FromViaBotId()
    {
        var bot = new MtProtoTL.User
        {
            id = 99,
            flags = MtProtoTL.User.Flags.bot | MtProtoTL.User.Flags.has_first_name,
            first_name = "HelperBot",
        };
        var users = new Dictionary<long, MtProtoTL.User> { [99] = bot };

        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_via_bot_id;
        msg.via_bot_id = 99;

        var built = BotGateway.BuildMessage(msg, users, null);

        var viaBot = Assert.IsType<Dictionary<string, object>>(built["via_bot"]);
        Assert.Equal(99L, (long)viaBot["id"]);
        Assert.Equal(true, viaBot["is_bot"]);
        Assert.Equal("HelperBot", (string)viaBot["first_name"]);
    }

    [Fact]
    public void BuildMessage_MapsViaBotFallback_WhenProfileUnknown()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_via_bot_id;
        msg.via_bot_id = 123;

        var built = BotGateway.BuildMessage(msg, null!, null);

        var viaBot = Assert.IsType<Dictionary<string, object>>(built["via_bot"]);
        Assert.Equal(123L, (long)viaBot["id"]);
        // via_bot_id всегда принадлежит боту, поэтому фолбэк — is_bot: true.
        Assert.Equal(true, viaBot["is_bot"]);
    }

    [Fact]
    public void BuildMessage_OmitsViaBot_WhenFlagAbsent()
    {
        var built = BotGateway.BuildMessage(NewMessage(), null!, null);

        Assert.False(built.ContainsKey("via_bot"));
    }

    private static MtProtoTL.Document NewDocument(params MtProtoTL.DocumentAttribute[] attributes) => new()
    {
        id = 500,
        access_hash = 123_456_789,
        dc_id = 2,
        mime_type = "application/octet-stream",
        size = 1024,
        attributes = attributes,
    };

    private static Dictionary<string, object> BuildMedia(MtProtoTL.Document doc)
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_media;
        msg.media = new MtProtoTL.MessageMediaDocument { document = doc };
        return BotGateway.BuildMessage(msg, null!, null);
    }

    [Fact]
    public void BuildMessage_MapsVideo()
    {
        var doc = NewDocument(
            new MtProtoTL.DocumentAttributeVideo { flags = 0, duration = 12.5, w = 640, h = 360 },
            new MtProtoTL.DocumentAttributeFilename { file_name = "clip.mp4" });
        doc.mime_type = "video/mp4";

        var built = BuildMedia(doc);

        Assert.False(built.ContainsKey("document"));
        var video = Assert.IsType<Dictionary<string, object>>(built["video"]);
        Assert.Equal(640, (int)video["width"]);
        Assert.Equal(360, (int)video["height"]);
        Assert.Equal(13, (int)video["duration"]);
        Assert.Equal("video/mp4", (string)video["mime_type"]);
        Assert.Equal("clip.mp4", (string)video["file_name"]);
        Assert.Equal(1024L, (long)video["file_size"]);
    }

    [Fact]
    public void BuildMessage_MapsVideoNote()
    {
        var doc = NewDocument(new MtProtoTL.DocumentAttributeVideo
        {
            flags = MtProtoTL.DocumentAttributeVideo.Flags.round_message,
            duration = 3,
            w = 200,
            h = 200,
        });

        var built = BuildMedia(doc);

        Assert.False(built.ContainsKey("video"));
        var note = Assert.IsType<Dictionary<string, object>>(built["video_note"]);
        Assert.Equal(200, (int)note["length"]);
        Assert.Equal(3, (int)note["duration"]);
    }

    [Fact]
    public void BuildMessage_MapsAudio()
    {
        var doc = NewDocument(
            new MtProtoTL.DocumentAttributeAudio
            {
                flags = MtProtoTL.DocumentAttributeAudio.Flags.has_title
                        | MtProtoTL.DocumentAttributeAudio.Flags.has_performer,
                duration = 180,
                title = "Song",
                performer = "Artist",
            },
            new MtProtoTL.DocumentAttributeFilename { file_name = "song.mp3" });
        doc.mime_type = "audio/mpeg";

        var built = BuildMedia(doc);

        var audio = Assert.IsType<Dictionary<string, object>>(built["audio"]);
        Assert.Equal(180, (int)audio["duration"]);
        Assert.Equal("Song", (string)audio["title"]);
        Assert.Equal("Artist", (string)audio["performer"]);
        Assert.Equal("song.mp3", (string)audio["file_name"]);
    }

    [Fact]
    public void BuildMessage_MapsVoice()
    {
        var doc = NewDocument(new MtProtoTL.DocumentAttributeAudio
        {
            flags = MtProtoTL.DocumentAttributeAudio.Flags.voice,
            duration = 5,
        });
        doc.mime_type = "audio/ogg";

        var built = BuildMedia(doc);

        Assert.False(built.ContainsKey("audio"));
        var voice = Assert.IsType<Dictionary<string, object>>(built["voice"]);
        Assert.Equal(5, (int)voice["duration"]);
        Assert.Equal("audio/ogg", (string)voice["mime_type"]);
    }

    [Fact]
    public void BuildMessage_MapsAnimation()
    {
        var doc = NewDocument(
            new MtProtoTL.DocumentAttributeAnimated(),
            new MtProtoTL.DocumentAttributeImageSize { w = 320, h = 200 });
        doc.mime_type = "image/gif";

        var built = BuildMedia(doc);

        var animation = Assert.IsType<Dictionary<string, object>>(built["animation"]);
        Assert.Equal(320, (int)animation["width"]);
        Assert.Equal(200, (int)animation["height"]);
        Assert.Equal("image/gif", (string)animation["mime_type"]);
    }

    [Fact]
    public void BuildMessage_MapsSticker()
    {
        var doc = NewDocument(
            new MtProtoTL.DocumentAttributeSticker { flags = 0, alt = "😀", stickerset = null! },
            new MtProtoTL.DocumentAttributeImageSize { w = 512, h = 512 });
        doc.mime_type = "application/x-tgsticker";

        var built = BuildMedia(doc);

        var sticker = Assert.IsType<Dictionary<string, object>>(built["sticker"]);
        Assert.Equal("regular", (string)sticker["type"]);
        Assert.Equal("😀", (string)sticker["emoji"]);
        Assert.Equal(512, (int)sticker["width"]);
        Assert.Equal(512, (int)sticker["height"]);
        Assert.Equal(true, sticker["is_animated"]);
        Assert.Equal(false, sticker["is_video"]);
    }

    [Fact]
    public void BuildMessage_MapsCustomEmojiSticker()
    {
        var doc = NewDocument(new MtProtoTL.DocumentAttributeCustomEmoji { alt = "🚀", stickerset = null! });
        doc.mime_type = "application/x-tgsticker";

        var built = BuildMedia(doc);

        var sticker = Assert.IsType<Dictionary<string, object>>(built["sticker"]);
        Assert.Equal("custom_emoji", (string)sticker["type"]);
        Assert.Equal("🚀", (string)sticker["emoji"]);
    }

    [Fact]
    public void BuildMessage_FallsBackToDocument_WhenNoMediaAttribute()
    {
        var doc = NewDocument(new MtProtoTL.DocumentAttributeFilename { file_name = "file.pdf" });
        doc.mime_type = "application/pdf";

        var built = BuildMedia(doc);

        Assert.True(built.ContainsKey("document"));
        Assert.False(built.ContainsKey("video"));
        Assert.False(built.ContainsKey("audio"));
        Assert.False(built.ContainsKey("sticker"));
    }

    [Fact]
    public void BuildMessage_MapsInlineKeyboard()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_reply_markup;
        msg.reply_markup = new MtProtoTL.ReplyInlineMarkup
        {
            flags = 0,
            rows =
            [
                new MtProtoTL.KeyboardInlineButtonRow
                {
                    buttons =
                    [
                        new MtProtoTL.KeyboardInlineButton
                        {
                            flags = 0,
                            text = "press",
                            type = new MtProtoTL.InlineButtonTypeCallback
                            {
                                flags = 0,
                                data = System.Text.Encoding.UTF8.GetBytes("cb_test_1"),
                            },
                        },
                        new MtProtoTL.KeyboardInlineButton
                        {
                            flags = 0,
                            text = "site",
                            type = new MtProtoTL.InlineButtonTypeUrl { url = "https://example.org" },
                        },
                    ],
                },
            ],
        };

        var built = BotGateway.BuildMessage(msg, null!, null);

        var markup = Assert.IsType<Dictionary<string, object>>(built["reply_markup"]);
        var rows = Assert.IsType<List<object>>(markup["inline_keyboard"]);
        var row = Assert.IsType<List<object>>(Assert.Single(rows));
        Assert.Equal(2, row.Count);

        var callback = Assert.IsType<Dictionary<string, object>>(row[0]);
        Assert.Equal("press", callback["text"]);
        Assert.Equal("cb_test_1", callback["callback_data"]);

        var url = Assert.IsType<Dictionary<string, object>>(row[1]);
        Assert.Equal("site", url["text"]);
        Assert.Equal("https://example.org", url["url"]);
    }

    [Fact]
    public void BuildMessage_MapsForceReplyFlagOfInlineMarkup()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_reply_markup;
        msg.reply_markup = new MtProtoTL.ReplyInlineMarkup
        {
            flags = MtProtoTL.ReplyInlineMarkup.Flags.force_reply,
            rows = [],
        };

        var built = BotGateway.BuildMessage(msg, null!, null);

        var markup = Assert.IsType<Dictionary<string, object>>(built["reply_markup"]);
        Assert.Equal(true, markup["force_reply"]);
        Assert.Empty(Assert.IsType<List<object>>(markup["inline_keyboard"]));
    }

    [Fact]
    public void BuildMessage_OmitsReplyMarkup_WhenAbsent()
    {
        var msg = NewMessage();

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.False(built.ContainsKey("reply_markup"));
    }

    [Fact]
    public void ReadReplyMarkupArg_ParsesCopyTextButton()
    {
        var args = new Dictionary<string, object>
        {
            ["reply_markup"] = """
                {"inline_keyboard":[[{"text":"copy code","copy_text":{"text":"npm i dsh"}}]]}
                """,
        };

        var markup = Assert.IsType<MtProtoTL.ReplyInlineMarkup>(BotGateway.ReadReplyMarkupArg(args));
        var button = Assert.Single(Assert.Single(markup.rows).buttons);
        var copy = Assert.IsType<MtProtoTL.InlineButtonTypeCopy>(button.type);
        Assert.Equal("npm i dsh", copy.copy_text);
        Assert.Equal("copy code", button.text);
    }

    [Fact]
    public void ReadReplyMarkupArg_SkipsCopyText_WhenTextMissing()
    {
        var args = new Dictionary<string, object>
        {
            ["reply_markup"] = """
                {"inline_keyboard":[[{"text":"no payload","copy_text":{}}]]}
                """,
        };

        var markup = Assert.IsType<MtProtoTL.ReplyInlineMarkup>(BotGateway.ReadReplyMarkupArg(args));
        Assert.Empty(Assert.Single(markup.rows).buttons);
    }

    [Fact]
    public void BuildMessage_LinkPreview_IsTextNotCaption()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_media | MtProtoTL.Message.Flags.has_entities;
        msg.entities = [new MtProtoTL.MessageEntityBold { offset = 0, length = 5 }];
        msg.media = new MtProtoTL.MessageMediaWebPage
        {
            webpage = new MtProtoTL.WebPage { url = "https://example.org/" },
        };

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.Equal("hello", built["text"]);
        Assert.False(built.ContainsKey("caption"));
        Assert.True(built.ContainsKey("entities"));
        Assert.False(built.ContainsKey("caption_entities"));

        var options = Assert.IsType<Dictionary<string, object>>(built["link_preview_options"]);
        Assert.Equal(false, options["is_disabled"]);
        Assert.Equal("https://example.org/", options["url"]);
    }

    [Fact]
    public void BuildMessage_LinkPreviewDisabled_WhenWebPageEmpty()
    {
        var msg = NewMessage();
        msg.flags = MtProtoTL.Message.Flags.has_media;
        msg.media = new MtProtoTL.MessageMediaWebPage { webpage = new MtProtoTL.WebPageEmpty() };

        var built = BotGateway.BuildMessage(msg, null!, null);

        Assert.Equal("hello", built["text"]);
        var options = Assert.IsType<Dictionary<string, object>>(built["link_preview_options"]);
        Assert.Equal(true, options["is_disabled"]);
    }
}
