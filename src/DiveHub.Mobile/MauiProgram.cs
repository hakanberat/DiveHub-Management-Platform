namespace DiveHub.Mobile;

public static class MauiProgram
{
    public static IServiceProvider Services { get; private set; } = null!;

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(_ => { });

        builder.Services.AddSingleton<SessionService>();
        builder.Services.AddSingleton<DiveHubApiClient>();
        builder.Services.AddSingleton<PushRegistrationService>();

        var app = builder.Build();
        Services = app.Services;
        return app;
    }
}
