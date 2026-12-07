namespace Zharfa.Api.Tests.Mabna;

using Microsoft.Data.SqlClient;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// PRD F1 AC6: off the company network, Sync now fails with a "company network not reachable"
/// message. A connect failure is told apart from a login failure; the text names no host or login.
/// </summary>
public class MabnaConnectivityTests
{
    [Theory]
    [InlineData(53)]      // network path not found
    [InlineData(-2)]      // connect timeout
    [InlineData(10061)]   // connection refused
    [InlineData(11001)]   // host not found
    [InlineData(0)]       // pre-login handshake / transport error
    public void Transport_errors_count_as_unreachable(int number) =>
        Assert.True(MabnaConnectivity.IsUnreachable(number));

    [Theory]
    [InlineData(18456)]   // login failed
    [InlineData(4060)]    // cannot open database
    public void Login_errors_are_not_network_problems(int number) =>
        Assert.False(MabnaConnectivity.IsUnreachable(number));

    [Fact]
    public void The_unreachable_text_is_persian_first_and_says_the_data_is_kept()
    {
        var ex = new MabnaSourceUnreachableException(53);

        Assert.StartsWith("شبکه شرکت در دسترس نیست", ex.Message);
        Assert.Contains("existing data is kept", ex.Message);
        Assert.IsAssignableFrom<MabnaSourceUnavailableException>(ex);
    }

    [Fact]
    public void A_failed_run_shows_the_unreachable_text()
    {
        var text = SyncRunner.SafeErrorMessage(new MabnaSourceUnreachableException(53));

        Assert.Contains("شبکه شرکت در دسترس نیست", text);
    }

    [Fact]
    public async Task A_refused_local_port_becomes_unreachable()
    {
        // 127.0.0.1 port 1: refused at once on the loopback interface; no external network is touched.
        await using var connection = new SqlConnection(
            "Server=tcp:127.0.0.1,1;Database=x;User Id=x;Password=x;Connect Timeout=3;ConnectRetryCount=0;TrustServerCertificate=True");

        await Assert.ThrowsAsync<MabnaSourceUnreachableException>(
            () => MabnaConnectivity.OpenAsync(connection, CancellationToken.None));
    }
}
