namespace DiveHub.Mobile;

public sealed class SessionService
{
    private const string TokenKey = "divehub_access_token";
    private const string ExpiresKey = "divehub_access_token_expires";
    private const string CartKey = "divehub_commerce_cart_key";

    public CurrentUser? User { get; private set; }

    public async Task<string?> GetTokenAsync()
    {
        var token = await SecureStorage.Default.GetAsync(TokenKey);
        var expiryText = await SecureStorage.Default.GetAsync(ExpiresKey);

        if (string.IsNullOrWhiteSpace(token) ||
            !DateTimeOffset.TryParse(expiryText, out var expiry) ||
            expiry <= DateTimeOffset.UtcNow.AddSeconds(15))
        {
            await ClearAsync();
            return null;
        }

        return token;
    }

    public async Task SetAsync(AuthTokenResponse token)
    {
        await SecureStorage.Default.SetAsync(TokenKey, token.AccessToken);
        await SecureStorage.Default.SetAsync(
            ExpiresKey,
            DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, token.ExpiresIn)).ToString("O"));
    }

    public void SetUser(CurrentUser user) => User = user;

    public async Task<Guid> GetCartKeyAsync()
    {
        var value = await SecureStorage.Default.GetAsync(CartKey);
        if (Guid.TryParse(value, out var key) && key != Guid.Empty)
            return key;

        key = Guid.NewGuid();
        await SecureStorage.Default.SetAsync(CartKey, key.ToString("D"));
        return key;
    }

    public Task ClearAsync()
    {
        SecureStorage.Default.Remove(TokenKey);
        SecureStorage.Default.Remove(ExpiresKey);
        User = null;
        return Task.CompletedTask;
    }
}
