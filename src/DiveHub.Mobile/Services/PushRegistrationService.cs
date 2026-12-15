namespace DiveHub.Mobile;

public sealed class PushRegistrationService(
    SessionService session,
    DiveHubApiClient api)
{
    private const string InstallationKey = "divehub_installation_id";
    private const string PendingTokenKey = "divehub_fcm_token";

    public async Task RegisterTokenAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return;

        await SecureStorage.Default.SetAsync(PendingTokenKey, token);

        if (await session.GetTokenAsync() is null)
            return;

        await api.RegisterDeviceAsync(await GetInstallationIdAsync(), token);
    }

    public async Task RegisterPendingAsync()
    {
        var token = await SecureStorage.Default.GetAsync(PendingTokenKey);
        if (!string.IsNullOrWhiteSpace(token))
            await RegisterTokenAsync(token);
    }

    public async Task UnregisterAsync()
    {
        if (await session.GetTokenAsync() is null)
            return;

        try
        {
            await api.UnregisterDeviceAsync(await GetInstallationIdAsync());
        }
        catch (ApiException)
        {
            // Local logout must still complete when the server is unavailable.
        }
        catch (HttpRequestException)
        {
        }
    }

    private static async Task<string> GetInstallationIdAsync()
    {
        var existing = await SecureStorage.Default.GetAsync(InstallationKey);
        if (!string.IsNullOrWhiteSpace(existing))
            return existing;

        var value = Guid.NewGuid().ToString("N");
        await SecureStorage.Default.SetAsync(InstallationKey, value);
        return value;
    }
}
