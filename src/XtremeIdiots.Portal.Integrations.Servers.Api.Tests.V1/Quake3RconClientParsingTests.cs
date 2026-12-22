using System.Reflection;
using Microsoft.Extensions.Logging;
using Moq;
using XtremeIdiots.Portal.Integrations.Servers.Api.Interfaces.V1;
using XtremeIdiots.Portal.Integrations.Servers.Api.Models.V1;
using XtremeIdiots.Portal.Integrations.Servers.Api.V1.Clients;
using XtremeIdiots.Portal.Repository.Abstractions.Constants.V1;

namespace XtremeIdiots.Portal.Integrations.Servers.Api.Tests.V1;

[Trait("Category", "Unit")]
public class Quake3RconClientParsingTests
{
    [Theory]
    [InlineData("7", "-42", "83", "25000", 7, -42, 83, 25000)]
    [InlineData("2147483648", "-42", "83", "25000", 0, -42, 83, 25000)]
    [InlineData("7", "2147483648", "83", "25000", 7, 0, 83, 25000)]
    [InlineData("7", "-2147483649", "83", "25000", 7, 0, 83, 25000)]
    [InlineData("7", "1-2", "83", "25000", 7, 0, 83, 25000)]
    [InlineData("7", "-42", "2147483648", "25000", 7, -42, 0, 25000)]
    [InlineData("7", "-42", "PRIM", "25000", 7, -42, 0, 25000)]
    [InlineData("7", "-42", "83", "2147483648", 7, -42, 83, 0)]
    public void ParsePlayers_KeepsMatchedRowsAndUsesZeroForInvalidNumbers(
        string num, string score, string ping, string rate,
        int expectedNum, int expectedScore, int expectedPing, int expectedRate)
    {
        var logger = new Mock<ILogger<Quake3RconClient>>();
        var client = new Quake3RconClient(logger.Object);
        var serverId = Guid.NewGuid();
        client.Configure(GameType.CallOfDuty4x, serverId, "localhost", 28960, "testpass");
        var status =
            "map: mp_test\n" +
            "num score ping playerid steamid name lastmsg address qport rate\n" +
            "--- ----- ---- -------- ------- ---- ------- ------- ----- ----\n" +
            "not a player row\n" +
            $"{num} {score} {ping} 1234567890123456789 0 Alice 1 10.0.0.1:28960 -7 {rate}\n";
        var method = typeof(Quake3RconClient).GetMethod("ParsePlayers", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);

        var players = Assert.IsType<List<IRconPlayer>>(method.Invoke(client, [status]));

        var player = Assert.IsType<Quake3RconPlayer>(Assert.Single(players));
        Assert.Equal((expectedNum, expectedScore, expectedPing, expectedRate), (player.Num, player.Score, player.Ping, player.Rate));
        Assert.Equal("1234567890123456789", player.Guid);
        Assert.Equal("Alice", player.Name);
        Assert.Equal("10.0.0.1", player.IpAddress);
        Assert.Equal("-7", player.QPort);
        var expectedMessage = $"[{serverId}] Player in slot {expectedNum} parsed from result";
        logger.Verify(log => log.Log(
            LogLevel.Debug, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString() == expectedMessage),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
        logger.Verify(log => log.Log(
            LogLevel.Debug, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Exactly(2));
    }
}
