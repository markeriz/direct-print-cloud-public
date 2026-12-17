namespace DirectPrintCloud.Contracts;

public sealed record OrganizationResponse(Guid Id, string Name, string Slug, bool IsActive);
public sealed record UpdateOrganizationRequest(string Name);
public sealed record MembershipResponse(Guid Id, Guid UserId, string Email, string DisplayName, string Role, bool IsActive);
public sealed record AddMemberRequest(string Email, string Role);
public sealed record UpdateMemberRequest(string Role, bool IsActive);
