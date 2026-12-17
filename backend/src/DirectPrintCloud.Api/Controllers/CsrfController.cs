using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class CsrfController(IAntiforgery antiforgery) : ControllerBase
{
    [HttpGet("csrf")]
    public IActionResult Get()
    {
        var token = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { token.HeaderName, token.FormFieldName, token.RequestToken });
    }
}
