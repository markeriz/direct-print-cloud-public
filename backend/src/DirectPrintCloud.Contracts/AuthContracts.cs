namespace DirectPrintCloud.Contracts;

public sealed record RegisterRequest(string Email, string Password, string DisplayName, string OrganizationName);
public sealed record LoginRequest(string Email, string Password);
public sealed record RefreshRequest(string RefreshToken);
public sealed record AuthResponse(Guid UserId, string AccessToken, DateTimeOffset AccessTokenExpiresAtUtc, string RefreshToken);
public sealed record CurrentUserResponse(Guid UserId, string Email, string DisplayName);
