namespace DiveHub.Application;

public sealed record RegisterDeviceRequest(
    string InstallationId,
    string Token,
    string Platform = "Android");

public sealed record UnregisterDeviceRequest(string InstallationId);
