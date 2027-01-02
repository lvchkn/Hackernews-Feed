using Api.Utils;
using Shared.Exceptions;
using Xunit;

namespace Tests.Unit;

public class ReturnUrlTests
{
    private static readonly string[] AllowedOrigins = ["https://client.example", "http://localhost:3000"];

    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("/feed?page=2", "/feed?page=2")]
    [InlineData("https://client.example", "https://client.example/")]
    [InlineData("https://CLIENT.example/feed?page=2#top", "https://client.example/feed?page=2#top")]
    [InlineData("http://localhost:3000/feed", "http://localhost:3000/feed")]
    public void Validate_ReturnsAllowedUrl(string? returnUrl, string expected)
    {
        // Act
        string actual = ReturnUrl.Validate(returnUrl, AllowedOrigins);

        // Assert
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("/\t/evil.example")]
    [InlineData("https://client.example.evil.example/")]
    [InlineData("https://client.example@evil.example/")]
    [InlineData("http://client.example/")]
    [InlineData("http://localhost:4000/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("feed")]
    public void Validate_ThrowsForOtherUrls(string returnUrl)
    {
        // Act & Assert
        Assert.Throws<QueryParameterException>(() => ReturnUrl.Validate(returnUrl, AllowedOrigins));
    }
}
