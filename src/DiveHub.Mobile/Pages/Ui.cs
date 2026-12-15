using DiveHub.Domain;
using Microsoft.Maui.Controls.Shapes;
using System.Globalization;

namespace DiveHub.Mobile;

public static class Theme
{
    public static readonly Color Navy = Color.FromArgb("#062B3A");
    public static readonly Color NavyRaised = Color.FromArgb("#0B3B4C");
    public static readonly Color Turquoise = Color.FromArgb("#007F83");
    public static readonly Color Aqua = Color.FromArgb("#32C9C5");
    public static readonly Color LightBackground = Color.FromArgb("#F3F7F8");
    public static readonly Color LightSurface = Colors.White;
    public static readonly Color LightSurfaceVariant = Color.FromArgb("#E8F0F2");
    public static readonly Color LightText = Color.FromArgb("#102A33");
    public static readonly Color LightMuted = Color.FromArgb("#526872");
    public static readonly Color LightOutline = Color.FromArgb("#C5D4D9");
    public static readonly Color DarkBackground = Color.FromArgb("#061820");
    public static readonly Color DarkSurface = Color.FromArgb("#0D2934");
    public static readonly Color DarkSurfaceVariant = Color.FromArgb("#173946");
    public static readonly Color DarkText = Color.FromArgb("#F3FAFC");
    public static readonly Color DarkMuted = Color.FromArgb("#B7C8CE");
    public static readonly Color DarkOutline = Color.FromArgb("#355560");
    public static readonly Color Success = Color.FromArgb("#087A55");
    public static readonly Color Warning = Color.FromArgb("#A65300");
    public static readonly Color Danger = Color.FromArgb("#B3261E");

    public static bool IsDark => Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark;
    public static Color Background => IsDark ? DarkBackground : LightBackground;
    public static Color Surface => IsDark ? DarkSurface : LightSurface;
    public static Color SurfaceVariant => IsDark ? DarkSurfaceVariant : LightSurfaceVariant;
    public static Color Text => IsDark ? DarkText : LightText;
    public static Color Muted => IsDark ? DarkMuted : LightMuted;
    public static Color Outline => IsDark ? DarkOutline : LightOutline;
}

public static class Ui
{
    public const double PagePadding = 20;
    public const double SectionSpacing = 24;
    public const double CardRadius = 20;

    public static void ApplyPage(Page page) => page.BackgroundColor = Theme.Background;

    public static Label PageTitle(string text) => new()
    {
        Text = text,
        FontSize = 28,
        FontAttributes = FontAttributes.Bold,
        TextColor = Theme.Text,
        LineBreakMode = LineBreakMode.WordWrap
    };

    public static Label Heading(string text) => PageTitle(text);

    public static Label SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 20,
        FontAttributes = FontAttributes.Bold,
        TextColor = Theme.Text
    };

    public static Label Subheading(string text) => SectionTitle(text);

    public static Label Body(string? text, Color? color = null) => new()
    {
        Text = text,
        FontSize = 15,
        TextColor = color ?? Theme.Text,
        LineBreakMode = LineBreakMode.WordWrap
    };

    public static Label Caption(string? text) => new()
    {
        Text = text,
        FontSize = 13,
        TextColor = Theme.Muted,
        LineBreakMode = LineBreakMode.WordWrap
    };

    public static VerticalStackLayout Card(params View[] children)
    {
        var geometry = new RoundRectangleGeometry { CornerRadius = new CornerRadius(CardRadius) };
        var card = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 10,
            BackgroundColor = Theme.Surface,
            Clip = geometry,
            Shadow = new Shadow
            {
                Brush = Colors.Black,
                Opacity = Theme.IsDark ? 0.22f : 0.09f,
                Radius = 12,
                Offset = new Point(0, 4)
            }
        };
        foreach (var child in children)
            card.Add(child);
        card.SizeChanged += (_, _) =>
        {
            if (card.Width > 0 && card.Height > 0)
                geometry.Rect = new Rect(0, 0, card.Width, card.Height);
        };
        return card;
    }

    public static Button Primary(string text) => Button(text, Theme.Turquoise, Colors.White);
    public static Button Secondary(string text) => Button(text, Theme.SurfaceVariant, Theme.IsDark ? Theme.DarkText : Theme.Navy);
    public static Button Danger(string text) => Button(text, Theme.Danger, Colors.White);

    public static Button Button(string text, Color background, Color foreground) => new()
    {
        Text = text,
        BackgroundColor = background,
        TextColor = foreground,
        CornerRadius = 16,
        Padding = new Thickness(18, 13),
        FontAttributes = FontAttributes.Bold,
        FontSize = 15,
        MinimumHeightRequest = 50
    };

    public static Entry Entry(string placeholder, Keyboard? keyboard = null, bool password = false) => new()
    {
        Placeholder = placeholder,
        Keyboard = keyboard ?? Keyboard.Default,
        IsPassword = password,
        TextColor = Theme.Text,
        PlaceholderColor = Theme.Muted,
        BackgroundColor = Theme.SurfaceVariant,
        ClearButtonVisibility = password ? ClearButtonVisibility.Never : ClearButtonVisibility.WhileEditing,
        MinimumHeightRequest = 54,
        Margin = new Thickness(0, 2)
    };

    public static Editor Editor(string placeholder) => new()
    {
        Placeholder = placeholder,
        TextColor = Theme.Text,
        PlaceholderColor = Theme.Muted,
        BackgroundColor = Theme.SurfaceVariant,
        AutoSize = EditorAutoSizeOption.TextChanges,
        MinimumHeightRequest = 96
    };

    public static Picker Picker(string title) => new()
    {
        Title = title,
        TextColor = Theme.Text,
        TitleColor = Theme.Muted,
        BackgroundColor = Theme.SurfaceVariant,
        MinimumHeightRequest = 54
    };

    public static DatePicker DatePicker(DateTime minimum, DateTime value) => new()
    {
        MinimumDate = minimum,
        Date = value,
        TextColor = Theme.Text,
        BackgroundColor = Theme.SurfaceVariant,
        MinimumHeightRequest = 54
    };

    public static VerticalStackLayout Field(string label, View control, string? helper = null)
    {
        var stack = new VerticalStackLayout { Spacing = 6 };
        stack.Add(new Label { Text = label, FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Theme.Text });
        stack.Add(control);
        if (!string.IsNullOrWhiteSpace(helper))
            stack.Add(Caption(helper));
        return stack;
    }

    public static Label StateLabel() => new()
    {
        HorizontalTextAlignment = TextAlignment.Center,
        TextColor = Theme.Muted,
        Margin = new Thickness(0, 16),
        FontSize = 14
    };

    public static View State(string symbol, string title, string message, Button? action = null)
    {
        var stack = new VerticalStackLayout { Padding = new Thickness(24, 34), Spacing = 10, HorizontalOptions = LayoutOptions.Fill };
        stack.Add(new Label { Text = symbol, FontSize = 34, HorizontalTextAlignment = TextAlignment.Center, TextColor = Theme.Turquoise });
        stack.Add(new Label { Text = title, FontSize = 18, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center, TextColor = Theme.Text });
        stack.Add(new Label { Text = message, HorizontalTextAlignment = TextAlignment.Center, TextColor = Theme.Muted });
        if (action is not null)
            stack.Add(action);
        return stack;
    }

    public static Border StatusChip(ReservationStatus status)
    {
        var (text, background, foreground) = status switch
        {
            ReservationStatus.Confirmed => ("Confirmed", Color.FromArgb("#D7F5E8"), Color.FromArgb("#075D43")),
            ReservationStatus.Rejected => ("Rejected", Color.FromArgb("#FDE2E0"), Color.FromArgb("#8E1E18")),
            ReservationStatus.Cancelled => ("Cancelled", Color.FromArgb("#FDE2E0"), Color.FromArgb("#8E1E18")),
            ReservationStatus.Completed => ("Completed", Color.FromArgb("#E0EAF8"), Color.FromArgb("#244F86")),
            ReservationStatus.NoShow => ("No show", Color.FromArgb("#ECE7F5"), Color.FromArgb("#59407A")),
            _ => ("Pending", Color.FromArgb("#FFF0D6"), Color.FromArgb("#844400"))
        };
        return new Border
        {
            BackgroundColor = background,
            StrokeThickness = 0,
            Padding = new Thickness(11, 5),
            HorizontalOptions = LayoutOptions.Start,
            StrokeShape = new RoundRectangle { CornerRadius = 99 },
            Content = new Label { Text = text, TextColor = foreground, FontSize = 12, FontAttributes = FontAttributes.Bold }
        };
    }

    public static Image RemoteImage(string? url, double height = 190) => new()
    {
        Source = string.IsNullOrWhiteSpace(url) ? null : ImageSource.FromUri(new Uri(url)),
        HeightRequest = height,
        Aspect = Aspect.AspectFill,
        IsVisible = !string.IsNullOrWhiteSpace(url)
    };

    public static string Friendly(Exception ex) => ex switch
    {
        SessionExpiredException => ex.Message,
        ApiException => ex.Message,
        HttpRequestException => "The API could not be reached. Check the selected API address.",
        TaskCanceledException => "The request timed out. Try again.",
        _ => "Something went wrong. Try again."
    };

    public static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);
}

public sealed class ReservationStatusBackgroundConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ReservationStatus.Confirmed => Color.FromArgb("#D7F5E8"),
        ReservationStatus.Rejected or ReservationStatus.Cancelled => Color.FromArgb("#FDE2E0"),
        ReservationStatus.Completed => Color.FromArgb("#E0EAF8"),
        ReservationStatus.NoShow => Color.FromArgb("#ECE7F5"),
        _ => Color.FromArgb("#FFF0D6")
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class ReservationStatusForegroundConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ReservationStatus.Confirmed => Color.FromArgb("#075D43"),
        ReservationStatus.Rejected or ReservationStatus.Cancelled => Color.FromArgb("#8E1E18"),
        ReservationStatus.Completed => Color.FromArgb("#244F86"),
        ReservationStatus.NoShow => Color.FromArgb("#59407A"),
        _ => Color.FromArgb("#844400")
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
