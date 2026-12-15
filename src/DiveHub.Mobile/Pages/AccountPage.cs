using System.Text.RegularExpressions;

namespace DiveHub.Mobile;

public sealed class ProfilePage : ContentPage
{
    private readonly SessionService session;
    private readonly DiveHubApiClient api;
    private readonly PushRegistrationService push;

    public ProfilePage(SessionService session, DiveHubApiClient api, PushRegistrationService push)
    {
        this.session = session;
        this.api = api;
        this.push = push;
        Ui.ApplyPage(this);
        Title = "Profile";
        Render();
    }

    private void Render()
    {
        var body = new VerticalStackLayout
        {
            Padding = new Thickness(Ui.PagePadding, 20, Ui.PagePadding, 36),
            Spacing = 18,
            Children =
            {
                Ui.PageTitle("Profile"),
                Ui.Caption("Manage your Dive Hub account and notifications.")
            }
        };

        if (session.User is null)
        {
            var signIn = Ui.Primary("Sign in");
            signIn.Clicked += async (_, _) => await Navigation.PushAsync(new SignInPage(session, api, push));
            var register = Ui.Secondary("Create account");
            register.Clicked += async (_, _) => await Navigation.PushAsync(new RegisterPage(session, api, push));
            body.Add(Ui.State("◉", "Welcome to Dive Hub", "Sign in to book an experience, track reservations and receive updates."));
            body.Add(signIn);
            body.Add(register);
        }
        else
        {
            var role = session.User.IsAdmin ? "Administrator" : "Customer";
            body.Add(Ui.Card(
                new Label { Text = "●", FontSize = 40, TextColor = Theme.Turquoise },
                Ui.SectionTitle(session.User.FullName),
                Ui.Body(session.User.Email),
                Ui.Caption(role)));

            var notifications = Ui.Secondary("Notifications");
            notifications.Clicked += async (_, _) => await Navigation.PushAsync(new NotificationsPage(api));
            body.Add(notifications);

            var signOut = Ui.Danger("Sign out");
            signOut.Clicked += async (_, _) =>
            {
                if (!await DisplayAlertAsync("Sign out", "Sign out of this device?", "Sign out", "Stay"))
                    return;
                signOut.IsEnabled = false;
                await push.UnregisterAsync();
                await session.ClearAsync();
                await App.ResetAsync();
            };
            body.Add(signOut);
        }

        Content = new ScrollView { Content = body };
    }
}

public sealed class SignInPage : ContentPage
{
    private readonly SessionService session;
    private readonly DiveHubApiClient api;
    private readonly PushRegistrationService push;
    private readonly Entry email = Ui.Entry("Email address", Keyboard.Email);
    private readonly Entry password = Ui.Entry("Password", password: true);
    private readonly Label state = Ui.StateLabel();
    private readonly Button submit = Ui.Primary("Sign in");

    public SignInPage(SessionService session, DiveHubApiClient api, PushRegistrationService push)
    {
        this.session = session;
        this.api = api;
        this.push = push;
        Title = "Sign in";
        Ui.ApplyPage(this);

        var reveal = Ui.Secondary("Show password");
        reveal.MinimumHeightRequest = 42;
        reveal.Clicked += (_, _) =>
        {
            password.IsPassword = !password.IsPassword;
            reveal.Text = password.IsPassword ? "Show password" : "Hide password";
        };
        submit.Clicked += async (_, _) => await SubmitAsync();
        password.Completed += async (_, _) => await SubmitAsync();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 20, Ui.PagePadding, 40),
                Spacing = 18,
                Children =
                {
                    Ui.PageTitle("Welcome back"),
                    Ui.Caption("Sign in to manage your bookings and notifications."),
                    Ui.Card(
                        Ui.Field("Email", email),
                        Ui.Field("Password", password),
                        reveal,
                        state,
                        submit)
                }
            }
        };
    }

    private async Task SubmitAsync()
    {
        state.IsVisible = true;
        state.TextColor = Theme.Danger;
        if (string.IsNullOrWhiteSpace(email.Text) || !email.Text.Contains('@') || string.IsNullOrEmpty(password.Text))
        {
            state.Text = "Enter a valid email address and password.";
            return;
        }

        submit.IsEnabled = false;
        state.TextColor = Theme.Muted;
        state.Text = "Signing in...";
        try
        {
            await CompleteSignInAsync(session, api, push, email.Text, password.Text);
            await App.ResetAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.TextColor = Theme.Danger;
            state.Text = Ui.Friendly(ex);
        }
        finally
        {
            submit.IsEnabled = true;
        }
    }

    internal static async Task CompleteSignInAsync(
        SessionService session,
        DiveHubApiClient api,
        PushRegistrationService push,
        string email,
        string password)
    {
        var token = await api.LoginAsync(email, password);
        await session.SetAsync(token);
        var user = await api.GetMeAsync();
        session.SetUser(user);
        if (user.IsCustomer)
            await api.MergeCartAsync();
        await push.RegisterPendingAsync();
    }
}

public sealed class RegisterPage : ContentPage
{
    private readonly SessionService session;
    private readonly DiveHubApiClient api;
    private readonly PushRegistrationService push;
    private readonly Entry fullName = Ui.Entry("Full name");
    private readonly Entry email = Ui.Entry("Email address", Keyboard.Email);
    private readonly Entry password = Ui.Entry("Password", password: true);
    private readonly Entry confirmPassword = Ui.Entry("Confirm password", password: true);
    private readonly Label state = Ui.StateLabel();
    private readonly Button submit = Ui.Primary("Create account");

    public RegisterPage(SessionService session, DiveHubApiClient api, PushRegistrationService push)
    {
        this.session = session;
        this.api = api;
        this.push = push;
        Title = "Create account";
        Ui.ApplyPage(this);

        var reveal = Ui.Secondary("Show passwords");
        reveal.MinimumHeightRequest = 42;
        reveal.Clicked += (_, _) =>
        {
            password.IsPassword = confirmPassword.IsPassword = !password.IsPassword;
            reveal.Text = password.IsPassword ? "Show passwords" : "Hide passwords";
        };
        submit.Clicked += async (_, _) => await SubmitAsync();

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(Ui.PagePadding, 20, Ui.PagePadding, 40),
                Spacing = 18,
                Children =
                {
                    Ui.PageTitle("Join Dive Hub"),
                    Ui.Caption("Create your customer account to reserve activities and courses."),
                    Ui.Card(
                        Ui.Field("Full name", fullName),
                        Ui.Field("Email", email),
                        Ui.Field("Password", password, "At least 12 characters with uppercase, lowercase and a number."),
                        Ui.Field("Confirm password", confirmPassword),
                        reveal,
                        state,
                        submit)
                }
            }
        };
    }

    private async Task SubmitAsync()
    {
        state.IsVisible = true;
        state.TextColor = Theme.Danger;
        var candidate = password.Text ?? "";
        if (string.IsNullOrWhiteSpace(fullName.Text) || string.IsNullOrWhiteSpace(email.Text) || !email.Text.Contains('@'))
        {
            state.Text = "Enter your full name and a valid email address.";
            return;
        }
        if (candidate.Length < 12 || !Regex.IsMatch(candidate, "[A-Z]") || !Regex.IsMatch(candidate, "[a-z]") || !Regex.IsMatch(candidate, "[0-9]"))
        {
            state.Text = "Password must be at least 12 characters and include uppercase, lowercase and a number.";
            return;
        }
        if (candidate != confirmPassword.Text)
        {
            state.Text = "Passwords do not match.";
            return;
        }

        submit.IsEnabled = false;
        state.TextColor = Theme.Muted;
        state.Text = "Creating account...";
        try
        {
            await api.RegisterAsync(fullName.Text!, email.Text!, candidate);
            await SignInPage.CompleteSignInAsync(session, api, push, email.Text!, candidate);
            await App.ResetAsync();
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException)
        {
            state.TextColor = Theme.Danger;
            state.Text = Ui.Friendly(ex);
        }
        finally
        {
            submit.IsEnabled = true;
        }
    }
}
