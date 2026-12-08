using Webhooks.API.Services;
using Xunit;

namespace Webhooks.API.Tests;

public class WildcardEventMatcherTests
{
    [Theory]
    [InlineData("status.completed.mobilemoney", "status.completed.mobilemoney", true)]
    [InlineData("status.completed.*", "status.completed.mobilemoney", true)]
    [InlineData("status.completed.*", "status.completed.ghipps", true)]
    [InlineData("status.*.card", "status.completed.card", true)]
    [InlineData("status.*.card", "status.failed.card", true)]
    [InlineData("status.*.*", "status.completed.mobilemoney", true)]
    [InlineData("status.*.*", "status.failed.card", true)]
    [InlineData("status.completed.*", "status.failed.mobilemoney", false)]
    [InlineData("status.failed.card", "status.completed.card", false)]
    [InlineData("status.*.mobilemoney", "status.completed.ghipps", false)]
    public void Matches_ReturnsExpectedResult(string pattern, string eventType, bool expected)
    {
        var result = WildcardEventMatcher.Matches(pattern, eventType);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Matches_WithEmptyStrings_ReturnsFalse()
    {
        Assert.False(WildcardEventMatcher.Matches("", "event"));
        Assert.False(WildcardEventMatcher.Matches("event", ""));
        Assert.False(WildcardEventMatcher.Matches("", ""));
    }

    [Fact]
    public void Matches_WithNullStrings_ReturnsFalse()
    {
        Assert.False(WildcardEventMatcher.Matches(null!, "event"));
        Assert.False(WildcardEventMatcher.Matches("event", null!));
    }

    [Fact]
    public void Matches_WithMismatchedPartCount_ReturnsFalse()
    {
        // pattern has 3 parts, event has 4
        Assert.False(WildcardEventMatcher.Matches("status.completed", "status.completed.mobilemoney.extra"));
    }

    [Fact]
    public void FindMatches_ReturnsOnlyMatchingPatterns()
    {
        var patterns = new[]
        {
            "status.completed.*",
            "status.failed.*",
            "status.*.card",
            "status.completed.mobilemoney"
        };

        var matches = WildcardEventMatcher.FindMatches(patterns, "status.completed.card").ToList();

        Assert.Contains("status.completed.*", matches);
        Assert.Contains("status.*.card", matches);
        Assert.DoesNotContain("status.failed.*", matches);
        Assert.DoesNotContain("status.completed.mobilemoney", matches);
    }

    [Fact]
    public void FindMatches_WithEmptyPatterns_ReturnsEmpty()
    {
        var matches = WildcardEventMatcher.FindMatches(Array.Empty<string>(), "status.completed.mobilemoney");
        Assert.Empty(matches);
    }

    [Fact]
    public void FindMatches_WithNoMatches_ReturnsEmpty()
    {
        var patterns = new[] { "status.failed.*", "status.*.crypto" };
        var matches = WildcardEventMatcher.FindMatches(patterns, "status.completed.card");
        Assert.Empty(matches);
    }
}

public class WebhookSecurityTests
{
    [Fact]
    public void GenerateSecret_ProducesValidSecret()
    {
        var secret = WebhookSecurity.GenerateSecret();

        Assert.NotEmpty(secret);
        Assert.StartsWith("whsec_", secret);
        Assert.True(secret.Length > 10);
    }

    [Fact]
    public void GenerateSecret_ProducesUniqueSeed()
    {
        var secret1 = WebhookSecurity.GenerateSecret();
        var secret2 = WebhookSecurity.GenerateSecret();

        Assert.NotEqual(secret1, secret2);
    }

    [Fact]
    public void Sign_ProducesConsistentSignature()
    {
        var secret = "test_secret";
        var timestamp = 1702033200000L;
        var body = "{\"test\": \"data\"}";

        var sig1 = WebhookSecurity.Sign(secret, timestamp, body);
        var sig2 = WebhookSecurity.Sign(secret, timestamp, body);

        Assert.Equal(sig1, sig2);
    }

    [Fact]
    public void Sign_ProducesHexFormat()
    {
        var secret = "test_secret";
        var timestamp = 1702033200000L;
        var body = "{\"test\": \"data\"}";

        var signature = WebhookSecurity.Sign(secret, timestamp, body);

        Assert.StartsWith("v1=", signature);
        // Should be hex after v1=
        var hexPart = signature.Substring(3);
        Assert.True(hexPart.All(c => "0123456789abcdef".Contains(c)));
    }

    [Fact]
    public void Sign_DifferentTimestamps_ProduceDifferentSignatures()
    {
        var secret = "test_secret";
        var body = "{\"test\": \"data\"}";

        var sig1 = WebhookSecurity.Sign(secret, 1702033200000L, body);
        var sig2 = WebhookSecurity.Sign(secret, 1702033200001L, body);

        Assert.NotEqual(sig1, sig2);
    }

    [Fact]
    public void Sign_DifferentBodies_ProduceDifferentSignatures()
    {
        var secret = "test_secret";
        var timestamp = 1702033200000L;

        var sig1 = WebhookSecurity.Sign(secret, timestamp, "{\"test\": \"data1\"}");
        var sig2 = WebhookSecurity.Sign(secret, timestamp, "{\"test\": \"data2\"}");

        Assert.NotEqual(sig1, sig2);
    }

    [Theory]
    [InlineData("https://example.com")]
    public async Task IsAllowedTargetAsync_WithValidHttpsUrl_ReturnsTrue(string url)
    {
        var result = await WebhookSecurity.IsAllowedTargetAsync(url, false);
        
        Assert.True(result);
    }

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("http://localhost:5000/webhook")]
    public async Task IsAllowedTargetAsync_WithHttpUrl_ReturnsFalseWhenPrivateNotAllowed(string url)
    {
        var result = await WebhookSecurity.IsAllowedTargetAsync(url, false);
        
        Assert.False(result);
    }

    [Theory]
    [InlineData("http://localhost:5000/webhook")]
    [InlineData("http://127.0.0.1:5000/webhook")]
    [InlineData("http://192.168.1.100/webhook")]
    public async Task IsAllowedTargetAsync_WithPrivateUrl_ReturnsTrueWhenAllowed(string url)
    {
        var result = await WebhookSecurity.IsAllowedTargetAsync(url, true);
        
        Assert.True(result);
    }

    [Theory]
    [InlineData("http://10.0.0.1/webhook")]
    [InlineData("http://172.16.0.1/webhook")]
    [InlineData("http://192.168.1.1/webhook")]
    public async Task IsAllowedTargetAsync_WithPrivateIpRange_ReturnsFalseWhenNotAllowed(string url)
    {
        var result = await WebhookSecurity.IsAllowedTargetAsync(url, false);
        
        Assert.False(result);
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("http://")]
    [InlineData("user:pass@example.com")]
    public async Task IsAllowedTargetAsync_WithInvalidUrl_ReturnsFalse(string url)
    {
        var result = await WebhookSecurity.IsAllowedTargetAsync(url, false);
        
        Assert.False(result);
    }

    [Fact]
    public async Task IsAllowedTargetAsync_WithUrlContainingUserInfo_ReturnsFalse()
    {
        var result = await WebhookSecurity.IsAllowedTargetAsync("https://user:password@example.com/webhook", false);
        
        Assert.False(result);
    }
}

public class StringExtensionsTests
{
    [Theory]
    [InlineData("short", 10, "short")]
    [InlineData("exactly10ch", 11, "exactly10ch")]
    [InlineData("this is longer than 10 characters", 10, "this is lo...")]
    [InlineData("", 10, "")]
    public void Truncate_ReturnsExpectedResult(string input, int maxLength, string expected)
    {
        var result = input.Truncate(maxLength);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Truncate_WithNullString_ReturnsEmpty()
    {
        string? nullStr = null;
        var result = nullStr.Truncate(10);
        Assert.Equal("", result);
    }

    [Fact]
    public void Truncate_WithZeroMaxLength_ReturnsEllipsis()
    {
        var result = "test".Truncate(0);
        Assert.Equal("...", result);
    }
}
