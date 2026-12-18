namespace DirectPrintCloud.Contracts;

public sealed record RegisterRequest(string Email, string Password, string DisplayName, string OrganizationName);
public sealed record LoginRequest(string Email, string Password);
public sealed record AuthResponse(Guid UserId, Guid OrganizationId, string AccessToken, DateTimeOffset AccessTokenExpiresAtUtc);
public sealed record CurrentUserResponse(Guid UserId, string Email, string DisplayName);
