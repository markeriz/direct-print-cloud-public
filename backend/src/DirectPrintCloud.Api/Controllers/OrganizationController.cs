using DirectPrintCloud.Contracts;
using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using DirectPrintCloud.Api.Security;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/organizations")]
public sealed class OrganizationController(DirectPrintCloudDbContext db) : ControllerBase
{
    [HttpGet("current")]
    public async Task<IActionResult> Current(CancellationToken cancellationToken)
    {
        var organization = await ResolveOrganizationAsync(cancellationToken);
        return organization is null ? Forbid() : Ok(new OrganizationResponse(organization.Id, organization.Name, organization.Slug, organization.IsActive));
    }

    [HttpPatch("current")]
    public async Task<IActionResult> Update([FromBody] UpdateOrganizationRequest request, CancellationToken cancellationToken)
    {
        var membership = await ResolveMembershipAsync(OrganizationRole.Admin, cancellationToken);
        if (membership is null) return Forbid();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 200) return ValidationProblem();
        membership.Organization.SetName(request.Name);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), membership.OrganizationId, GetUserId(), null, "organization.updated", "Organization", membership.OrganizationId, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new OrganizationResponse(membership.Organization.Id, membership.Organization.Name, membership.Organization.Slug, membership.Organization.IsActive));
    }

    [HttpGet("current/members")]
    public async Task<IActionResult> Members([FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var membership = await ResolveMembershipAsync(null, cancellationToken);
        if (membership is null) return Forbid();
        page = Math.Clamp(page, 1, int.MaxValue);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var memberships = await db.OrganizationMemberships.Include(x => x.User)
            .Where(x => x.OrganizationId == membership.OrganizationId)
            .OrderBy(x => x.User.NormalizedEmail).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new MembershipResponse(x.Id, x.UserId, x.User.Email, x.User.DisplayName, x.Role.ToString(), x.IsActive)).ToListAsync(cancellationToken);
        return Ok(memberships);
    }

    [HttpPost("current/members")]
    public async Task<IActionResult> AddMember([FromBody] AddMemberRequest request, CancellationToken cancellationToken)
    {
        var membership = await ResolveMembershipAsync(OrganizationRole.Admin, cancellationToken);
        if (membership is null) return Forbid();
        if (!Enum.TryParse<OrganizationRole>(request.Role, true, out var role) || role == OrganizationRole.Owner)
            return ValidationProblem();
        var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == request.Email.Trim().ToUpperInvariant(), cancellationToken);
        if (user is null) return Problem("User was not found.", statusCode: 404, title: "Not found");
        if (await db.OrganizationMemberships.AnyAsync(x => x.OrganizationId == membership.OrganizationId && x.UserId == user.Id, cancellationToken))
            return Problem("User is already a member.", statusCode: 409, title: "Conflict");
        var created = new OrganizationMembership(Guid.NewGuid(), membership.OrganizationId, user.Id, role);
        db.OrganizationMemberships.Add(created);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), membership.OrganizationId, GetUserId(), null, "membership.added", "OrganizationMembership", created.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new MembershipResponse(created.Id, user.Id, user.Email, user.DisplayName, role.ToString(), true));
    }

    [HttpPatch("current/members/{membershipId:guid}")]
    public async Task<IActionResult> UpdateMember(Guid membershipId, [FromBody] UpdateMemberRequest request, CancellationToken cancellationToken)
    {
        var acting = await ResolveMembershipAsync(OrganizationRole.Admin, cancellationToken);
        if (acting is null) return Forbid();
        var target = await db.OrganizationMemberships.Include(x => x.User).SingleOrDefaultAsync(x => x.Id == membershipId && x.OrganizationId == acting.OrganizationId, cancellationToken);
        if (target is null) return NotFound();
        if (!Enum.TryParse<OrganizationRole>(request.Role, true, out var role)) return ValidationProblem();
        if (target.Role == OrganizationRole.Owner && role != OrganizationRole.Owner)
        {
            var ownerCount = await db.OrganizationMemberships.CountAsync(x => x.OrganizationId == acting.OrganizationId && x.Role == OrganizationRole.Owner && x.IsActive, cancellationToken);
            if (ownerCount <= 1) return Problem("The final Owner cannot be removed or demoted.", statusCode: 409, title: "Conflict");
        }
        target.SetRole(role); target.SetActive(request.IsActive);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), acting.OrganizationId, GetUserId(), null, "membership.updated", "OrganizationMembership", target.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new MembershipResponse(target.Id, target.UserId, target.User.Email, target.User.DisplayName, target.Role.ToString(), target.IsActive));
    }

    [HttpDelete("current/members/{membershipId:guid}")]
    public async Task<IActionResult> RemoveMember(Guid membershipId, CancellationToken cancellationToken)
    {
        var acting = await ResolveMembershipAsync(OrganizationRole.Admin, cancellationToken);
        if (acting is null) return Forbid();
        var target = await db.OrganizationMemberships.SingleOrDefaultAsync(x => x.Id == membershipId && x.OrganizationId == acting.OrganizationId, cancellationToken);
        if (target is null) return NotFound();
        if (target.Role == OrganizationRole.Owner)
        {
            var ownerCount = await db.OrganizationMemberships.CountAsync(x => x.OrganizationId == acting.OrganizationId && x.Role == OrganizationRole.Owner && x.IsActive, cancellationToken);
            if (ownerCount <= 1) return Problem("The final Owner cannot be removed.", statusCode: 409, title: "Conflict");
        }
        target.SetActive(false);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), acting.OrganizationId, GetUserId(), null, "membership.removed", "OrganizationMembership", target.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private async Task<Organization?> ResolveOrganizationAsync(CancellationToken cancellationToken)
    {
        var membership = await ResolveMembershipAsync(null, cancellationToken);
        return membership?.Organization;
    }

    private async Task<OrganizationMembership?> ResolveMembershipAsync(OrganizationRole? minimumRole, CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (!userId.HasValue) return null;
        Guid organizationId;
        if (OrganizationContext.TryGetOrganizationId(Request, out var headerId)) organizationId = headerId;
        else if (!Guid.TryParse(User.FindFirstValue("organization_id"), out organizationId)) return null;
        var membership = await db.OrganizationMemberships.Include(x => x.Organization)
            .SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.UserId == userId.Value && x.IsActive, cancellationToken);
        if (membership is null || !membership.Organization.IsActive) return null;
        if (minimumRole is not null)
        {
            if (minimumRole == OrganizationRole.Owner && membership.Role != OrganizationRole.Owner) return null;
            if (minimumRole == OrganizationRole.Admin && membership.Role is not (OrganizationRole.Owner or OrganizationRole.Admin)) return null;
        }
        return membership;
    }

    private Guid? GetUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        return Guid.TryParse(value, out var id) ? id : null;
    }
}
