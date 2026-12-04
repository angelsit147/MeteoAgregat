using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace MeteoAgregat.IntegrationTests;

[ApiController]
[Route("__tests")]
public sealed class DiagnosticsController : ControllerBase
{
    [HttpGet("failure")]
    public IActionResult Failure() => throw new InvalidOperationException("sensitive-canary");

    [HttpPost("validation")]
    public IActionResult Validation(ProbeInput input) => Ok(input);
}

public sealed class ProbeInput
{
    [Required, StringLength(20)]
    public string? Name
    {
        get; set;
    }
}
