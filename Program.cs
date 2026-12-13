using Authentication.API;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Weather_Agg.Authentication.API;
using Weather_Agg.Services.Background;
using Weather_Agg.Services.Service;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddSingleton<IWeatherAggregationService, WeatherAggregationService>();
builder.Services.AddSingleton<WeatherAggregationJobQueue>();
builder.Services.AddSingleton<IWeatherAggregationJobQueue>(serviceProvider =>
    serviceProvider.GetRequiredService<WeatherAggregationJobQueue>());
builder.Services.AddHostedService(serviceProvider =>
    serviceProvider.GetRequiredService<WeatherAggregationJobQueue>());
builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["ApiKey"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            Name = ApiKeyAuthenticationOptions.HeaderName,
            In = ParameterLocation.Header,
            Description = "Enter the API key."
        };

        return Task.CompletedTask;
    });

    options.AddOperationTransformer((operation, context, _) =>
    {
        if (context.Description.ActionDescriptor.EndpointMetadata?.OfType<IAuthorizeData>().Any() == true)
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("ApiKey", context.Document)] = []
            });
        }

        return Task.CompletedTask;
    });
});
builder.Services
    .AddAuthentication(ApiKeyAuthenticationOptions.DefaultScheme)
    .AddScheme<ApiKeyAuthenticationOptions, APIAuthenticationHandler>(
        ApiKeyAuthenticationOptions.DefaultScheme, _ => { });
builder.Services.AddAuthorization();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => { options.SwaggerEndpoint("/openApi/v1.json", "API V1"); });
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.MapGet("/public", () => "None Authenticated users can read this");

app.MapGet("/secure", () => "API key has been successfully validated")
   .RequireAuthorization();

app.Run();
