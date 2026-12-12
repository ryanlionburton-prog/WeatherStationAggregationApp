using Microsoft.AspNetCore.Authentication;

namespace Weather_Agg.Authentication.API;

public sealed class ApiKeyAuthenticationOptions : AuthenticationSchemeOptions
{
    public const string DefaultScheme = "ApiKey";
    public const string HeaderName = "X-API-Key";
}