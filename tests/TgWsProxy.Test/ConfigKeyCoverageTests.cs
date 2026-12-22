using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TgWsProxy.Application.StartConfig;
using TgWsProxy.Domain;
using Xunit;

namespace TgWsProxy.Test;

/// <summary>
/// Сторожевые тесты на «дрейф» ключей конфигурации (P1-2 из
/// <c>docs/code-review-2026-12-07.md</c>).
/// <para>
/// <c>PUT /api/config</c> классифицирует изменения через <see cref="ConfigDtoMapper"/> и три
/// приватных набора ключей в <see cref="ConfigUpdateService"/>: hot, listener и startup-only.
/// Ключ, забытый во всех трёх наборах, не ошибка компиляции и не ошибка валидатора — правка
/// молча теряется, при этом API отвечает <c>200</c> и «сохранено». Эти тесты превращают такую
/// забывчивость в красный тест: свойства <see cref="Config"/> и <see cref="ConfigDto"/>
/// перечисляются рефлексией, поэтому новое поле без классификации валит тесты.
/// </para>
/// </summary>
public sealed class ConfigKeyCoverageTests
{
    private const BindingFlags InstanceDeclared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>
    /// Производные свойства <see cref="Config"/>, которые не пишутся в файл и не приходят в
    /// патче: <c>H2Enabled</c> вычисляется из <c>cfProxy.*</c> и <c>disableSecure</c>.
    /// </summary>
    private static readonly HashSet<string> ConfigDerivedLeaves = [with(StringComparer.Ordinal), "h2Enabled"];

    [Fact]
    public void EveryConfigKeyIsClassified()
    {
        var classified = ClassifiedKeys();
        var missing = ConfigLeafPaths().Where(path => !classified.Contains(path) && !ConfigDerivedLeaves.Contains(path)).ToList();

        Assert.True(
            missing.Count == 0,
            "Ключи конфигурации не попали ни в один набор ConfigUpdateService (HotKeys, " +
            "ListenerKeys, StartupOnlyKeys) — правка через PUT /api/config будет молча " +
            "проигнорирована: " + string.Join(", ", missing));
    }

    /// <summary>
    /// Наборы не должны содержать ключей, которых нет в конфиге: такой ключ никогда не
    /// появится в диффе, то есть мёртвая запись скрывает опечатку.
    /// </summary>
    [Fact]
    public void ClassifiedKeysExistInConfig()
    {
        var leaves = ConfigLeafPaths();
        var unknown = ClassifiedKeys().Where(key => !leaves.Contains(key)).ToList();

        Assert.True(
            unknown.Count == 0,
            "ConfigUpdateService перечисляет ключи, которых нет в Config: " + string.Join(", ", unknown));
    }

    /// <summary>
    /// Один ключ — ровно в одном наборе. Пересечение наборов делает поведение зависимым от
    /// порядка проверок в <c>ApplyAsync</c> (startup-only проверяется первым и молча выигрывает).
    /// </summary>
    [Fact]
    public void ClassifiedSetsDoNotOverlap()
    {
        var all = ConfigUpdateServiceKeySets().SelectMany(static set => set).ToList();
        var duplicated = all
            .GroupBy(static key => key, StringComparer.Ordinal)
            .Where(static group => group.Count() > 1)
            .Select(static group => group.Key)
            .ToList();

        Assert.True(
            duplicated.Count == 0,
            "Ключ присутствует более чем в одном наборе: " + string.Join(", ", duplicated));
    }

    /// <summary>Применение полного DTO к конфигу по умолчанию обязано быть идемпотентным.</summary>
    [Fact]
    public void FromConfigThenApply_IsIdempotent()
    {
        var defaults = NewDefaults();
        var once = RoundTrip(defaults);
        var twice = RoundTrip(once);

        Assert.Equal(ConfigFileLoader.Serialize(ConfigDtoMapper.FromConfig(once)), ConfigFileLoader.Serialize(ConfigDtoMapper.FromConfig(twice)));
    }

    /// <summary>
    /// Каждый изменённый лист конфига обязан быть виден в диффе DTO. Иначе правка реально
    /// применится к кандидату (и, возможно, к файлу), но не попадёт ни в одну категорию —
    /// тот же класс ошибки, что и забытый ключ.
    /// </summary>
    [Fact]
    public void EveryConfigLeafProducesDiffEntry()
    {
        var source = ConfigDtoMapper.FromConfig(_changedConfig.Value);
        var baseline = ConfigDtoMapper.FromConfig(NewDefaults());
        var diff = Diff(baseline, source);
        var missing = ConfigLeafPaths()
            .Where(path => !diff.Contains(path) && !ConfigDerivedLeaves.Contains(path))
            .ToList();

        Assert.True(
            missing.Count == 0,
            "Изменения конфига не попали в дифф DTO: " + string.Join(", ", missing));
    }

    /// <summary>Листья DTO и конфига совпадают: иначе правка либо не применится, либо не увидится.</summary>
    [Fact]
    public void DtoLeavesMatchConfigLeaves()
    {
        var configLeaves = ConfigLeafPaths();
        var dtoLeaves = LeafPaths(typeof(ConfigDto));

        var extra = dtoLeaves.Where(path => !configLeaves.Contains(path)).ToList();
        Assert.True(extra.Count == 0, "В ConfigDto есть ключи без пары в Config: " + string.Join(", ", extra));

        var missing = configLeaves
            .Where(path => !dtoLeaves.Contains(path) && !ConfigDerivedLeaves.Contains(path))
            .ToList();
        Assert.True(missing.Count == 0, "В ConfigDto не хватает ключей Config: " + string.Join(", ", missing));
    }

    /// <summary>
    /// Конфиг, у которого часть полей отличается от значения по умолчанию. Служит источником
    /// для проверки диффа.
    /// </summary>
    private static readonly Lazy<Config> _changedConfig = new(() =>
    {
        var config = NewDefaults();
        Mutate(config);
        return config;
    });

    /// <summary>Конфиг «как после чтения файла»: значения по умолчанию плюс умолчания источника.</summary>
    private static Config NewDefaults()
    {
        var config = new Config();
        ConfigDefaults.Apply(config);
        return config;
    }

    /// <summary>
    /// Меняет по одному листу каждого вложенного блока. Намеренно задевает максимум полей,
    /// которые легко потерять при добавлении: вложенные блоки и коллекции верхнего уровня.
    /// </summary>
    private static void Mutate(Config config)
    {
        config.MtProto.Port = Nudge(config.MtProto.Port);
        config.MtProto.PublicHost = Nudge(config.MtProto.PublicHost);
        config.MtProto.DcIp.Add("1.2.3.4:443");
        config.MtProto.AllowInvalidCertificates = !config.MtProto.AllowInvalidCertificates;
        config.MtProto.WsMaxFrameBytes = Nudge(config.MtProto.WsMaxFrameBytes);
        config.MtProto.WsConnectTimeoutSeconds = Nudge(config.MtProto.WsConnectTimeoutSeconds);
        config.MtProto.SocketBufferKb = Nudge(config.MtProto.SocketBufferKb);
        config.MtProto.WsPoolSize = Nudge(config.MtProto.WsPoolSize);

        config.AllowIp.Add("10.0.0.1");
        config.DenyIp.Add("10.0.0.2");

        // Коллекция токенов сравнивается в диффе целиком: меняем имя, чтобы ключ "tokens"
        // действительно оказался изменённым (секрет здесь не нужен).
        if (config.Tokens.Count == 0)
        {
            config.Tokens.Add(new ProxyToken { Id = "coverage", Name = "coverage", Secret = "00000000000000000000000000000000" });
        }

        config.Tokens[0].Name = Nudge(config.Tokens[0].Name);

        config.Verbose = !config.Verbose;
        config.MaxConnections++;
        config.RateLimitPerIp++;
        config.RateLimitWindowSeconds = Nudge(config.RateLimitWindowSeconds);
        config.WebApiToken = Nudge(config.WebApiToken);
        config.PrometheusTopPeers = Nudge(config.PrometheusTopPeers);
        config.EnableSwagger = !config.EnableSwagger;
        config.TimeseriesWindowSeconds = Nudge(config.TimeseriesWindowSeconds);
        config.TimeseriesStepSeconds = Nudge(config.TimeseriesStepSeconds);
        config.DisableSecure = !config.DisableSecure;
        config.FakeTlsDomain = Nudge(config.FakeTlsDomain);
        config.ProxyProtocol = !config.ProxyProtocol;
        config.ForceTestDc = !config.ForceTestDc;

        config.Stats.Enabled = !config.Stats.Enabled;
        config.Stats.TtlSeconds = Nudge(config.Stats.TtlSeconds);
        config.Stats.MaxPeers = Nudge(config.Stats.MaxPeers);

        config.Logs.Path = Nudge(config.Logs.Path);
        config.Logs.MaxMegabytes = (int)config.Logs.MaxMegabytes + 1;
        config.Logs.RetainedFileCount = Nudge(config.Logs.RetainedFileCount);

        config.CfProxy.Enabled = !config.CfProxy.Enabled;
        config.CfProxy.H2Media = !config.CfProxy.H2Media;
        config.CfProxy.Domains.Add("cf.example.com");
        config.CfProxy.WorkerDomains.Add("worker.example.com");

        config.WebProxy.Enabled = !config.WebProxy.Enabled;
        config.WebProxy.Port = Nudge(config.WebProxy.Port);
        config.WebProxy.BasePath = Nudge(config.WebProxy.BasePath);
        config.WebProxy.PublicHost = Nudge(config.WebProxy.PublicHost);
        config.WebProxy.CertPath = Nudge(config.WebProxy.CertPath);
        config.WebProxy.CertPassword = Nudge(config.WebProxy.CertPassword);
        config.WebProxy.CarrierMode = Nudge(config.WebProxy.CarrierMode);
        config.WebProxy.MaxSessions = Nudge(config.WebProxy.MaxSessions);
        config.WebProxy.MaxSessionsPerIp = Nudge(config.WebProxy.MaxSessionsPerIp);
        config.WebProxy.MaxStreamsPerSession = Nudge(config.WebProxy.MaxStreamsPerSession);
        config.WebProxy.MaxStreams = Nudge(config.WebProxy.MaxStreams);
        config.WebProxy.MaxPendingBytesPerSession = Nudge(config.WebProxy.MaxPendingBytesPerSession);
        config.WebProxy.MaxPendingItemsPerSession = Nudge(config.WebProxy.MaxPendingItemsPerSession);
        config.WebProxy.IdleSessionTimeoutSeconds = Nudge(config.WebProxy.IdleSessionTimeoutSeconds);

        config.Otel.Enabled = !config.Otel.Enabled;
        config.Otel.ServiceName = Nudge(config.Otel.ServiceName);
        config.Otel.Endpoint = Nudge(config.Otel.Endpoint);
        config.Otel.Protocol = Nudge(config.Otel.Protocol);
        config.Otel.ExportTraces = !config.Otel.ExportTraces;
        config.Otel.ExportLogs = !config.Otel.ExportLogs;
        config.Otel.ExportMetrics = !config.Otel.ExportMetrics;

        config.BotApi.Enabled = !config.BotApi.Enabled;
        config.BotApi.DataDir = Nudge(config.BotApi.DataDir);
        config.BotApi.Host = Nudge(config.BotApi.Host);
        config.BotApi.Port = Nudge(config.BotApi.Port);
        config.BotApi.Secret = Nudge(config.BotApi.Secret);
        config.BotApi.MaxUploadBytes = config.BotApi.MaxUploadBytes + 1;
        config.BotApi.MaxFileCacheBytes = config.BotApi.MaxFileCacheBytes + 1;
        config.BotApi.RequestsPerSecondPerToken = Nudge(config.BotApi.RequestsPerSecondPerToken);
    }

    private static int Nudge(int value) => value + 1;


    private static string Nudge(string? value) => (value ?? "example") + "-x";

    private static Config RoundTrip(Config source)
    {
        var target = new Config();
        ConfigDtoMapper.Apply(ConfigDtoMapper.FromConfig(source), target);
        return target;
    }

    /// <summary>Те же ключи, что и в приватных наборах <see cref="ConfigUpdateService"/>.</summary>
    private static IEnumerable<IReadOnlySet<string>> ConfigUpdateServiceKeySets()
        => typeof(ConfigUpdateService)
            .GetFields(BindingFlags.Static | BindingFlags.NonPublic)
            .Where(static field => field.Name.EndsWith("Keys", StringComparison.Ordinal)
                && typeof(IEnumerable<string>).IsAssignableFrom(field.FieldType))
            .Select(static field => (IReadOnlySet<string>)field.GetValue(null)!);

    private static HashSet<string> ClassifiedKeys()
        => ConfigUpdateServiceKeySets().SelectMany(static set => set).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Повторяет разбор диффа из <see cref="ConfigUpdateService"/>: вложенные объекты
    /// разворачиваются по точкам, массивы и скаляры сравниваются целиком.
    /// </summary>
    private static List<string> Diff(ConfigDto before, ConfigDto after)
    {
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var leftNode = System.Text.Json.JsonSerializer.SerializeToNode(before, options);
        var rightNode = System.Text.Json.JsonSerializer.SerializeToNode(after, options);
        if (leftNode is not JsonObject left || rightNode is not JsonObject right)
        {
            return [];
        }

        var changed = new List<string>();
        CollectChanges(left, right, "", changed);
        return changed;
    }

    private static void CollectChanges(JsonObject left, JsonObject right, string prefix, List<string> changed)
    {
        foreach (var (key, value) in right)
        {
            var path = prefix.Length == 0 ? key : $"{prefix}.{key}";

            if (value is JsonObject childRight
                && left.TryGetPropertyValue(key, out var prev) && prev is JsonObject childLeft)
            {
                CollectChanges(childLeft, childRight, path, changed);
                continue;
            }

            if (!left.TryGetPropertyValue(key, out var previous) || !JsonNode.DeepEquals(previous, value))
            {
                changed.Add(path);
            }
        }
    }

    /// <summary>Пути листьев <see cref="Config"/> в camelCase, как в JSON.</summary>
    private static HashSet<string> ConfigLeafPaths() => LeafPaths(typeof(Config));

    /// <summary>
    /// Разворачивает дерево типов в набор путей листьев. Коллекции считаются листом целиком:
    /// дифф сравнивает массивы одним верхнеуровневым ключом (см. <c>CollectChanges</c>).
    /// </summary>
    private static HashSet<string> LeafPaths(Type type)
    {
        var leaves = new HashSet<string>(StringComparer.Ordinal);
        Walk(type, "", leaves);
        return leaves;
    }

    private static void Walk(Type type, string prefix, HashSet<string> leaves)
    {
        foreach (var property in type.GetProperties(InstanceDeclared))
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var valueType = property.PropertyType;
            // Имя ключа в JSON: явный [JsonPropertyName] приоритетнее camelCase-политики
            // (ConfigDto.MtProto объявлен как "mtproto" — иначе пути не совпадут с диффом).
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? CamelCase(property.Name);
            var path = prefix.Length == 0 ? name : $"{prefix}.{name}";

            if (IsLeaf(valueType))
            {
                leaves.Add(path);
                continue;
            }

            if (property.GetSetMethod(nonPublic: true) is null)
            {
                // Read-only вложенный объект (класс): в дифф он не попадает, разворачивать нечего.
                continue;
            }

            Walk(valueType, path, leaves);
        }
    }

    private static bool IsLeaf(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsPrimitive
            || underlying.IsEnum
            || underlying == typeof(string)
            || underlying == typeof(decimal)
            || typeof(System.Collections.IEnumerable).IsAssignableFrom(type);
    }

    private static string CamelCase(string name)
        => name.Length == 0 ? name : new StringBuilder(name.Length).Append(char.ToLowerInvariant(name[0])).Append(name, 1, name.Length - 1).ToString();
}
