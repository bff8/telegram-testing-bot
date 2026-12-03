using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using TestingBot.Bot;
using TestingBot.Configuration;
using TestingBot.Data;
using TestingBot.Services;

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddJsonFile("appsettings.Secrets.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables("TESTINGBOT_");

builder.Services.Configure<BotOptions>(builder.Configuration.GetSection(BotOptions.SectionName));
builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<TestService>();
builder.Services.AddSingleton<ITelegramBotClient>(provider =>
{
    var options = provider.GetRequiredService<IOptions<BotOptions>>().Value;
    return new TelegramBotClient(options.Token);
});
builder.Services.AddHostedService<BotHostedService>();

using var host = builder.Build();

var botOptions = host.Services.GetRequiredService<IOptions<BotOptions>>().Value;
if (string.IsNullOrWhiteSpace(botOptions.Token))
{
    Console.WriteLine("Bot token is not configured.");
    return;
}

host.Services.GetRequiredService<Database>().Initialize();
await host.RunAsync();
