using Polly;

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

using XtremeIdiots.Portal.Integrations.Servers.Api.Interfaces.V1;
using XtremeIdiots.Portal.Integrations.Servers.Api.Models.V1;
using XtremeIdiots.Portal.Integrations.Servers.Api.V1.Helpers;
using XtremeIdiots.Portal.Integrations.Servers.Abstractions.Models.V1.Rcon;
using XtremeIdiots.Portal.Repository.Abstractions.Constants.V1;

namespace XtremeIdiots.Portal.Integrations.Servers.Api.V1.Clients;

public partial class Quake3RconClient(ILogger logger) : IRconClient, IPlayerRosterRconClient, IRulesNativeRconClient, IMapRotationRconClient
{
    private readonly ILogger _logger = logger;

    private const string Ipv4Pattern = @"(?:(?:25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])\.){3}(?:25[0-5]|2[0-4][0-9]|1[0-9][0-9]|[1-9]?[0-9])";
    private const string BracketedIpv6Pattern = @"\[(?:[0-9A-Fa-f:.%]+)\]";
    private const string BareIpv6Pattern = @"(?:[0-9A-Fa-f]{0,4}:){2,}[0-9A-Fa-f:%.]*";
    private const string IpAddressPattern = @"(?<ip>(?:" + BracketedIpv6Pattern + @"|" + Ipv4Pattern + @"|" + BareIpv6Pattern + @"))";
    private static readonly char[] InvalidTellMessageCharacters = [';', '\r', '\n'];

    [GeneratedRegex(@"^\s*(?<num>[0-9]+)\s+(?<score>[0-9-]+)\s+(?<ping>[0-9]+)\s+(?<guid>[0-9]+)\s+(?<name>.*?)\s+(?<lastmsg>[0-9]+?)\s+" + IpAddressPattern + @":?(?<addressPort>-?[0-9]{1,5})\s*(?<qPort>-?[0-9]{1,5})\s+(?<rate>[0-9]+)$", RegexOptions.None, 1000)]
    private static partial Regex CallOfDuty2PlayerRegex();

    [GeneratedRegex(@"^\s*(?<num>[0-9]+)\s+(?<score>[0-9-]+)\s+(?<ping>[0-9]+)\s+(?<guid>[0-9a-f]{32})\s+(?<name>.*?)\s+(?<lastmsg>[0-9]+?)\s+" + IpAddressPattern + @":?(?<addressPort>-?[0-9]{1,5})\s*(?<qPort>-?[0-9]{1,5})\s+(?<rate>[0-9]+)$", RegexOptions.None, 1000)]
    private static partial Regex CallOfDuty4PlayerRegex();

    [GeneratedRegex(@"^\s*(?<num>[0-9]+)\s+(?<score>[0-9-]+)\s+(?<ping>[0-9]+|PRIM|ZMBI|CNCT)\s+(?<guid>[0-9]{19})\s+(?:[0-9]+)\s+(?<name>.*?)\s+(?<lastmsg>[0-9]+?)\s+" + IpAddressPattern + @":?(?<addressPort>-?[0-9]{1,5})\s*(?<qPort>-?[0-9]{1,5})\s+(?<rate>[0-9]+)$", RegexOptions.None, 1000)]
    private static partial Regex CallOfDuty4xPlayerRegex();

    [GeneratedRegex(@"^\s*(?<num>[0-9]+)\s+(?<score>[0-9-]+)\s+(?<ping>[0-9]+)\s+(?<guid>[0-9]+)\s+(?<name>.*?)\s+(?<lastmsg>[0-9]+?)\s+" + IpAddressPattern + @":?(?<addressPort>-?[0-9]{1,5})\s*(?<qPort>-?[0-9]{1,5})\s+(?<rate>[0-9]+)$", RegexOptions.None, 1000)]
    private static partial Regex CallOfDuty5PlayerRegex();

    [GeneratedRegex("^" + Ipv4Pattern + "$", RegexOptions.None, 1000)]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"^:?-?[0-9]{1,5}\s*-?[0-9]{1,5}\s+[0-9]+$", RegexOptions.None, 1000)]
    private static partial Regex AddressSuffixRegex();

    protected GameType GameType { get; private set; }
    private string? _hostname;
    private int _queryPort;
    private string? _rconPassword;

    protected Guid ServerId { get; private set; }

    public void Configure(GameType gameType, Guid gameServerId, string hostname, int queryPort, string rconPassword)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger.LogDebug("[{GameServerId}] Configuring Quake3 rcon client for {GameType} with endpoint {Hostname}:{QueryPort}", gameServerId, gameType, hostname, queryPort);

        GameType = gameType;
        ServerId = gameServerId;
        _hostname = hostname;
        _queryPort = queryPort;
        _rconPassword = rconPassword;
    }

    public List<IRconPlayer> GetPlayers()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get a list of players from the server", ServerId);

        return ParsePlayers(PlayerStatus());
    }

    public (List<IRconPlayer> Players, RconRosterObservationDto Roster) GetPlayersWithRoster(CancellationToken cancellationToken)
    {
        var status = PlayerStatus(cancellationToken);
        return (ParsePlayers(status), RconRosterParser.Parse(status, GameTypeRegex(GameType), "guid"));
    }

    private List<IRconPlayer> ParsePlayers(string playerStatus)
    {
        var players = new List<IRconPlayer>();
        var lines = playerStatus.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        for (var i = 3; i < lines.Count; i++)
        {
            var line = lines[i];
            var match = GameTypeRegex(GameType).Match(line);

            if (!match.Success)
            {
                continue;
            }

            var num = match.Groups["num"].Value;
            var score = match.Groups["score"].Value;
            var ping = match.Groups["ping"].Value;
            var guid = match.Groups["guid"].Value;
            var name = match.Groups["name"].Value.Trim();
            var ipAddress = GetPlayerIpAddress(line, match);
            var qPort = match.Groups["qPort"].Value;
            var rate = match.Groups["rate"].Value;

            var numInt = int.TryParse(num, out int parsedNum) ? parsedNum : 0;
            var scoreInt = int.TryParse(score, out int parsedScore) ? parsedScore : 0;
            var pingInt = int.TryParse(ping, out int parsedPing) ? parsedPing : 0;
            var rateInt = int.TryParse(rate, out int parsedRate) ? parsedRate : 0;

            _logger.LogDebug("[{GameServerId}] Player in slot {Slot} parsed from result", ServerId, numInt);

            players.Add(new Quake3RconPlayer
            {
                Num = numInt,
                Score = scoreInt,
                Ping = pingInt,
                Guid = guid,
                Name = name,
                IpAddress = ipAddress,
                QPort = qPort,
                Rate = rateInt
            });
        }

        return players;
    }

    public async Task<string> GetCurrentMap()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get current map from the server", ServerId);

        try
        {
            var serverInfo = await GetServerInfo();

            // Parse the server info to extract the mapname
            // Server info format is key-value pairs separated by newlines: "mapname mp_crash\nsv_hostname ..."
            var lines = serverInfo.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var trimmedLine = line.Trim();
                if (trimmedLine.StartsWith("mapname "))
                {
                    var mapName = trimmedLine["mapname ".Length..].Trim();
                    _logger.LogDebug("[{GameServerId}] Current map is {MapName}", ServerId, mapName);
                    return mapName;
                }
            }

            _logger.LogWarning("[{GameServerId}] Map name not found in server info", ServerId);
            return "Unknown";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[{GameServerId}] Failed to get current map from server", ServerId);
            return "Unknown";
        }
    }

    public Task Say(string message)
        => Say(message, CancellationToken.None);

    public Task Say(string message, CancellationToken cancellationToken)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to send '{message}' to the server", ServerId, message);

        // Many game servers do not emit a response payload for `say`, so treat this command
        // as best-effort fire-and-forget to avoid false failures from receive timeouts.
        GetCommandPackets($"say \"{FrameChatMessage(message)}\"", skipReceive: true, cancellationToken: cancellationToken);

        return Task.CompletedTask;
    }

    public Task<List<Quake3QueryMap>> GetMaps() => GetMaps(CancellationToken.None);

    public Task<List<Quake3QueryMap>> GetMaps(CancellationToken cancellationToken)
    {
        if (GameType is not (GameType.CallOfDuty2 or GameType.CallOfDuty4 or GameType.CallOfDuty4x or GameType.CallOfDuty5))
        {
            throw new NotSupportedException($"Game type {GameType} is not supported");
        }

        var packets = Policy.Handle<Exception>(ex => ex is not OperationCanceledException)
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
                _logger.LogWarning("[{GameServerId}] Failed to query map rotation - retry count: {Count}", ServerId, retryCount))
            .Execute(token => GetCommandPackets("sv_mapRotation", cancellationToken: token), cancellationToken);

        return Task.FromResult(CodMapRotationParser.ParsePackets(packets, GameType));
    }

    public Task<string> Restart()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to send restart the server", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) => { _logger.LogWarning("[{serverName}] Failed to execute rcon command - retry count: {count}", ServerId, retryCount); })
            .Execute(() => GetCommandPackets("quit", true));

        return Task.FromResult("Restart command sent to the server");
    }

    public Task<string> RestartMap()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to restart the current map", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) => { _logger.LogWarning("[{serverName}] Failed to execute rcon command - retry count: {count}", ServerId, retryCount); })
            .Execute(() => GetCommandPackets("map_restart"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> FastRestartMap()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to fast restart the current map", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) => { _logger.LogWarning("[{serverName}] Failed to execute rcon command - retry count: {count}", ServerId, retryCount); })
            .Execute(() => GetCommandPackets("fast_restart"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> NextMap()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to rotate to the next map", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) => { _logger.LogWarning("[{serverName}] Failed to execute rcon command - retry count: {count}", ServerId, retryCount); })
            .Execute(() => GetCommandPackets("map_rotate"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> KickPlayer(int clientId)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to kick client ID {ClientId} from the server", ServerId, clientId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute kick command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"clientkick {clientId}"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> BanPlayer(int clientId)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to ban client ID {ClientId} from the server", ServerId, clientId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute ban command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"banClient {clientId}"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> KickPlayerByName(string name)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to kick player by name {Name} from the server", ServerId, name);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute kick command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"kick \"{name}\""));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> KickAllPlayers()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to kick all players from the server", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute kickall command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets("kickall"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> BanPlayerByName(string name)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to ban player by name {Name} from the server", ServerId, name);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute ban command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"banUser \"{name}\""));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> TempBanPlayerByName(string name)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to temporarily ban player by name {Name} from the server", ServerId, name);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute tempban command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"tempBanUser \"{name}\""));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> TempBanPlayer(int clientId)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to temporarily ban client ID {ClientId} from the server", ServerId, clientId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute tempban command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"tempBanClient {clientId}"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> UnbanPlayer(string name)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to unban player by name {Name} from the server", ServerId, name);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute unban command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"unbanuser \"{name}\""));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> TellPlayer(int clientId, string message)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to send message to client ID {ClientId}", ServerId, clientId);

        var sanitizedMessage = SanitizeTellMessage(message);

        // Some servers do not emit a payload for `tell`; treat this as best-effort fire-and-forget.
        GetCommandPackets($"tell {clientId} \"{sanitizedMessage}\"", skipReceive: true);

        return Task.FromResult("Tell command sent to player");
    }

    public Task<string> TellPlayer(int clientId, string message, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(clientId);
        ValidateRulesMessage(message);
        GetCommandPackets($"tell {clientId} \"{FrameChatMessage(message)}\"", skipReceive: true, cancellationToken: cancellationToken);
        return Task.FromResult("Tell command sent to player");
    }

    public Task DispatchKick(int clientId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(clientId);
        GetCommandPackets($"clientkick {clientId}", skipReceive: true, cancellationToken: cancellationToken);
        return Task.CompletedTask;
    }

    public Task DispatchPublicMessage(string message, CancellationToken cancellationToken)
    {
        ValidateRulesMessage(message);
        GetCommandPackets($"say \"{FrameChatMessage(message)}\"", skipReceive: true, cancellationToken: cancellationToken);
        return Task.CompletedTask;
    }

    public Task DispatchPrivateMessage(int clientId, string message, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(clientId);
        ValidateRulesMessage(message);
        GetCommandPackets($"tell {clientId} \"{FrameChatMessage(message)}\"", skipReceive: true, cancellationToken: cancellationToken);
        return Task.CompletedTask;
    }

    private static void ValidateRulesMessage(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        if (message.Length > 256 || message.Any(c => c < 32 || c > 126 || c is ';' or '"' or '\\'))
        {
            throw new ArgumentException("Message cannot be safely represented in a Quake RCON command.", nameof(message));
        }

    }

    protected string FrameChatMessage(string message) =>
        GameType == GameType.CallOfDuty4x ? "\u0015" + message : message;

    private static string SanitizeTellMessage(string message)
    {
        var normalizedMessage = message?.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedMessage);

        if (normalizedMessage.IndexOfAny(InvalidTellMessageCharacters) >= 0)
        {
            throw new ArgumentException("Message contains unsupported characters.", nameof(message));
        }

        return normalizedMessage.Replace("\"", "\\\"");
    }

    public Task<string> ChangeMap(string mapName)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to change map to {MapName}", ServerId, mapName);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute map change command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets($"map {mapName}"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> GetServerInfo()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get server info", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute serverinfo command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets("serverinfo"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> GetSystemInfo()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get system info", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute systeminfo command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets("systeminfo"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> GetCommandList()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get command list", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute cmdlist command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets("cmdlist"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> GetCvarList()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get cvar list", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute cvarlist command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets("cvarlist"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> GetDvarList()
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get dvar list", ServerId);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{ServerName}] Failed to execute dvarlist command - retry count: {Count}", ServerId, retryCount);
            })
            .Execute(() => GetCommandPackets("dvarlist"));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> GetDvar(string dvarName)
        => GetDvar(dvarName, CancellationToken.None);

    public Task<string> GetDvar(string dvarName, CancellationToken cancellationToken)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to get dvar {DvarName}", ServerId, dvarName);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{GameServerId}] Failed to get dvar {DvarName} - retry count: {Count}", ServerId, dvarName, retryCount);
            })
            .Execute(token => GetCommandPackets(dvarName, cancellationToken: token), cancellationToken);

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> SetDvar(string dvarName, string value)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to set dvar {DvarName}", ServerId, dvarName);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{GameServerId}] Failed to set dvar {DvarName} - retry count: {Count}", ServerId, dvarName, retryCount);
            })
            .Execute(() => GetCommandPackets($"set {dvarName} \"{value}\""));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public Task<string> SetaDvar(string dvarName, string value)
    {
        _logger.LogDebug("[{GameServerId}] Attempting to seta dvar {DvarName}", ServerId, dvarName);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{GameServerId}] Failed to seta dvar {DvarName} - retry count: {Count}", ServerId, dvarName, retryCount);
            })
            .Execute(() => GetCommandPackets($"seta {dvarName} \"{value}\""));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    public virtual Task<string> TakeScreenshot(string playerIdentifier, CancellationToken cancellationToken = default)
    {
        return SendCommandWithRetry(
            $"getss {playerIdentifier}",
            "Attempting to trigger screenshot for player identifier {PlayerIdentifier}",
            "Failed to trigger screenshot for player identifier {PlayerIdentifier}",
            cancellationToken,
            playerIdentifier);
    }

    private string PlayerStatus(CancellationToken cancellationToken = default)
    {
        var packets = Policy.Handle<Exception>(ex => ex is not OperationCanceledException)
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) => { _logger.LogWarning("[{serverName}] Failed to execute rcon command - retry count: {count}", ServerId, retryCount); })
            .Execute(token => GetCommandPackets("status", cancellationToken: token), cancellationToken);

        _logger.LogDebug("[{GameServerId}] Total status packets retrieved from server: {Count}", ServerId, packets.Count);

        return GetStringFromPackets(packets);
    }

    private string GetStringFromPackets(List<byte[]> packets)
    {
        var responseText = new StringBuilder();

        foreach (var packet in packets)
        {
            var text = Encoding.ASCII.GetString(packet);
            if (text.Length > 4 && text.AsSpan(4, 5).SequenceEqual("print"))
            {
                text = text[10..];
            }

            responseText.Append(text);
        }

        return responseText.ToString();
    }

    private static Regex GameTypeRegex(GameType gameType)
    {
        return gameType switch
        {
            GameType.CallOfDuty2 => CallOfDuty2PlayerRegex(),
            GameType.CallOfDuty4 => CallOfDuty4PlayerRegex(),
            GameType.CallOfDuty4x => CallOfDuty4xPlayerRegex(),
            GameType.CallOfDuty5 => CallOfDuty5PlayerRegex(),
            _ => throw new NotSupportedException($"Game type {gameType} is not supported")
        };
    }

    private static string NormalizeIpAddress(string ipAddress)
    {
        if (ipAddress.Length > 2 && ipAddress[0] == '[' && ipAddress[^1] == ']')
        {
            return ipAddress[1..^1];
        }

        return ipAddress;
    }

    private string? GetPlayerIpAddress(string line, Match match)
    {
        var ip = match.Groups["ip"];
        if (GameType != GameType.CallOfDuty4 || !Ipv4Regex().IsMatch(ip.Value))
        {
            return NormalizeIpAddress(ip.Value);
        }

        var endpointAndColumns = line.AsSpan(ip.Index);
        var lastOctetStart = ip.Value.LastIndexOf('.') + 1;
        // Check every possible last-octet boundary, including alternate port/qport splits.
        for (var length = lastOctetStart + 1; length <= lastOctetStart + 3 && length < endpointAndColumns.Length; length++)
        {
            if (length != ip.Length &&
                Ipv4Regex().IsMatch(endpointAndColumns[..length]) &&
                AddressSuffixRegex().IsMatch(endpointAndColumns[length..]))
            {
                return null;
            }
        }

        return ip.Value;
    }

    private static byte[] ExecuteCommandPacket(string rconPassword, string command)
    {
        //ÿÿÿÿrcon {rconPassword} {command}
        byte[] prefix = [0xFF, 0xFF, 0xFF, 0xFF];
        var commandText = $"rcon {rconPassword} {command}";
        var commandBytes = Encoding.ASCII.GetBytes(commandText);

        return [.. prefix, .. commandBytes];
    }

    private List<byte[]> GetCommandPackets(string command, bool skipReceive = false, CancellationToken cancellationToken = default)
    {
        UdpClient udpClient = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var commandBytes = ExecuteCommandPacket(_rconPassword, command);
            var remoteIpEndPoint = new IPEndPoint(IPAddress.Any, 0);

            udpClient = new UdpClient() { Client = { SendTimeout = 5000, ReceiveTimeout = 5000 } };
            using var cancellationRegistration = cancellationToken.Register(() =>
            {
                try
                {
                    udpClient.Close();
                }
                catch
                {
                    // If disposal races with completion, ignore and let normal flow continue.
                }
            });

            udpClient.Connect(_hostname, _queryPort);
            udpClient.Send(commandBytes, commandBytes.Length);

            var datagrams = new List<byte[]>();
            if (!skipReceive)
            {
                do
                {
                    var datagramBytes = udpClient.Receive(ref remoteIpEndPoint);
                    datagrams.Add(datagramBytes);

                    if (udpClient.Available == 0)
                    {
                        if (cancellationToken.WaitHandle.WaitOne(500))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }
                    }
                } while (udpClient.Available > 0);
            }

            return datagrams;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (SocketException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[{serverName}] Failed to execute rcon command", ServerId);
            throw;
        }
        finally
        {
            udpClient?.Dispose();
        }
    }

    private static IEnumerable<TimeSpan> GetRetryTimeSpans()
    {
        var random = new Random();

        return
        [
            TimeSpan.FromSeconds(random.Next(1)),
            TimeSpan.FromSeconds(random.Next(3)),
            TimeSpan.FromSeconds(random.Next(5))
        ];
    }

    protected Task<string> SendCommandWithRetry(
        string command,
        string debugMessage,
        string warningMessage,
        params object?[] debugMessageArgs)
    {
        _logger.LogDebug("[{GameServerId}] " + debugMessage, [ServerId, .. debugMessageArgs]);

        var packets = Policy.Handle<Exception>()
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{GameServerId}] " + warningMessage + " - retry count: {Count}", [ServerId, .. debugMessageArgs, retryCount]);
            })
            .Execute(() => GetCommandPackets(command));

        return Task.FromResult(GetStringFromPackets(packets));
    }

    protected Task<string> SendMessageCommand(string command, CancellationToken cancellationToken = default)
    {
        GetCommandPackets(command, skipReceive: true, cancellationToken: cancellationToken);
        return Task.FromResult("Message command dispatched; player delivery unconfirmed.");
    }

    protected Task<string> SendCommandWithRetry(
        string command,
        string debugMessage,
        string warningMessage,
        CancellationToken cancellationToken,
        params object?[] debugMessageArgs)
    {
        _logger.LogDebug("[{GameServerId}] " + debugMessage, [ServerId, .. debugMessageArgs]);

        cancellationToken.ThrowIfCancellationRequested();

        var packets = Policy.Handle<Exception>(ex => ex is not OperationCanceledException)
            .WaitAndRetry(GetRetryTimeSpans(), (result, timeSpan, retryCount, context) =>
            {
                _logger.LogWarning("[{GameServerId}] " + warningMessage + " - retry count: {Count}", [ServerId, .. debugMessageArgs, retryCount]);
            })
            .Execute(token => GetCommandPackets(command, cancellationToken: token), cancellationToken);

        return Task.FromResult(GetStringFromPackets(packets));
    }
}
