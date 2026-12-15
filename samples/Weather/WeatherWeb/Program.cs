using Commandeer.Asp;
using Commandeer.Cmd;
using Commandeer.Console;
using Commandeer.Cqrs.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using WeatherSample;
using WeatherWeb;

// The weather web app (MVP samples 4.1): an ordinary minimal API with its own store, options, logging, health check,
// GET /api/cities, GET /api/forecast and a chart page, which gains Commandeer in a few lines. -r runs the thin client
// and builds nothing; -p runs lines with the app's container and configuration and starts no web server; otherwise
// the app runs as usual, with the attach pipe listening beside Kestrel.
if (await CommandeerAttach.TryRunClientAsync(args)) return;

var builder = WebApplication.CreateBuilder(CommandeerAttach.WithoutOwnArguments(args));

// the app's own DI stack, as it was before Commandeer
builder.Services.AddWeatherSample();
builder.Services.AddSingleton<RequestCounter>();
builder.Services.Configure<WeatherOptions>(builder.Configuration.GetSection(WeatherOptions.Section));
builder.Services.AddHealthChecks();
builder.Services.AddAuthorization();
builder.Services.AddOptions<AuthorizationOptions>()
    .Configure<IOptions<WeatherOptions>>((authorization, weather) =>
        authorization.AddPolicy("Ops", policy => policy.RequireRole(weather.Value.OpsRole)));

// added for Commandeer: the same handlers, the same singletons
builder.Services.AddCommandeer(typeof(ForecastQuery).Assembly, typeof(Program).Assembly)
    .AddAttach();

var app = builder.Build();

app.MapGet("/api/cities", (IWeatherStore store, RequestCounter counter) =>
{
    counter.Increment();
    return store.Cities;
});
app.MapGet("/api/forecast", async (string city, int days, IQueryDispatcher queries, RequestCounter counter) =>
{
    counter.Increment();
    var result = await queries.QueryAsync(new ForecastQuery(city, days));    // the same handler as the desktop app
    return result.IsSuccess
        ? Results.Ok(result.Value)
        : Results.Problem(result.Error.Message, statusCode: result.Error.Code switch
        {
            Error.NotFoundCode => StatusCodes.Status404NotFound,
            Error.ValidationCode => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError,
        });
});
app.MapHealthChecks("/health");
app.MapAttachQueries();                                                  // every query, to any caller of the app's account
app.MapAttach<AddReadingCommand>().RequireAuthorization("Ops");          // the app's own policy, as on an endpoint
app.UseDefaultFiles();                                                   // / is wwwroot/index.html, the chart page
app.UseStaticFiles();

await app.RunOrProcessAsync(args);                                       // -p: run here and exit, no web server
