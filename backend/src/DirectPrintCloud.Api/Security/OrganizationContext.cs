namespace DirectPrintCloud.Api.Security;

public static class OrganizationContext
{
    public static bool TryGetOrganizationId(HttpRequest request, out Guid organizationId)
        => Guid.TryParse(request.Headers["X-Organization-Id"].FirstOrDefault(), out organizationId);
}

public sealed record OrganizationContextResult(Guid OrganizationId, Guid? UserId);
