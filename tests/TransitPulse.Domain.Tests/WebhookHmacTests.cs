namespace TransitPulse.Domain.Tests;

public sealed class WebhookHmacTests
{
    [Fact]
    public void Sign_and_Verify_round_trip()
    {
        const string secret = "test-webhook-secret";
        const string body = """{"dedupKey":"hsl/1009+55/20261130T1200Z","status":"confirmed"}""";

        var header = WebhookHmac.Sign(secret, body);

        Assert.StartsWith(WebhookHmac.Prefix, header, StringComparison.Ordinal);
        Assert.True(WebhookHmac.Verify(secret, body, header));
        Assert.False(WebhookHmac.Verify(secret, body + "x", header));
        Assert.False(WebhookHmac.Verify(secret, body, header + "00"));
        Assert.False(WebhookHmac.Verify(secret, body, null));
    }

    [Fact]
    public void Sign_rejects_an_empty_secret()
    {
        Assert.Throws<ArgumentException>(() => WebhookHmac.Sign("", "body"));
    }
}
