namespace DiveHub.Web;

public static class CommerceCartCookie
{
    public const string Name = "DiveHub.Cart";
    private const string ItemKey = "DiveHub.Cart.Key";

    public static Guid Get(HttpContext context)
    {
        if (context.Items.TryGetValue(ItemKey, out var current) && current is Guid currentKey)
            return currentKey;

        if (context.Request.Cookies.TryGetValue(Name, out var value) &&
            Guid.TryParse(value, out var key) &&
            key != Guid.Empty)
        {
            return key;
        }

        throw new InvalidOperationException("Commerce cart cookie was not initialized.");
    }

    public static void Ensure(HttpContext context, bool isDevelopment)
    {
        if (context.Request.Cookies.TryGetValue(Name, out var value) &&
            Guid.TryParse(value, out var key) &&
            key != Guid.Empty)
        {
            context.Items[ItemKey] = key;
            return;
        }

        var newKey = Guid.NewGuid();
        context.Items[ItemKey] = newKey;
        context.Response.Cookies.Append(
            Name,
            newKey.ToString("D"),
            new CookieOptions
            {
                HttpOnly = true,
                IsEssential = true,
                SameSite = SameSiteMode.Lax,
                Secure = !isDevelopment,
                MaxAge = TimeSpan.FromDays(30),
                Path = "/"
            });
    }
}
