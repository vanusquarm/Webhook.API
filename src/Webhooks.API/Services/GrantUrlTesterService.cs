namespace Webhooks.API.Services;

public interface IGrantUrlTesterService
{
    Task<bool> TestGrantUrl(string destinationUrl, string grantUrl, string token);
}

public class GrantUrlTesterService : IGrantUrlTesterService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<GrantUrlTesterService> _logger;

    public GrantUrlTesterService(IHttpClientFactory httpClientFactory, ILogger<GrantUrlTesterService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<bool> TestGrantUrl(string destinationUrl, string grantUrl, string token)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient("webhooks");
            using var request = new HttpRequestMessage(HttpMethod.Options, grantUrl);
            
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Add("Authorization", $"Bearer {token}");
            }

            var response = await client.SendAsync(request);
            
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Grant URL test failed for {GrantUrl}: {StatusCode}", grantUrl, response.StatusCode);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing grant URL {GrantUrl}", grantUrl);
            return false;
        }
    }
}
