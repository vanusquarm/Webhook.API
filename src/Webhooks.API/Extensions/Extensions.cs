using System.Security.Claims;

namespace Webhooks.API.Extensions;

public static class ClaimsExtensions
{
    public static string GetUserId(this ClaimsPrincipal user)
    {
        return user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? 
               user.FindFirst("sub")?.Value ?? 
               throw new InvalidOperationException("User ID not found in claims");
    }
}
