using System.Net.Mime;
using Andor.Assets.Application.Tax;
using Andor.Assets.Contracts;
using Andor.Authentication.Jwt;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Assets.RestApi;

/// <summary>"Resumo para o IRS". The service checks the person's access to the account on every call.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class TaxSummaryController(ITaxSummaryService service) : BaseController
{
    /// <summary>Sales and dividends of a year. Without <paramref name="year"/>, the latest one that has any.</summary>
    [AllowMcpToken]
    [HttpGet("tax-summary")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<TaxSummaryOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] Guid accountId, [FromQuery] int? year, CancellationToken cancellationToken)
        => Result(await service.GetAsync(accountId, year, cancellationToken));

    /// <summary>The same summary as a workbook. <paramref name="lang"/>: pt-BR, en or es.</summary>
    [HttpGet("tax-summary/file")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Download([FromRoute] Guid accountId, [FromQuery] int? year, [FromQuery] string? lang,
        CancellationToken cancellationToken)
    {
        var result = await service.FileAsync(accountId, year, lang, cancellationToken);
        return result is { IsSuccess: true, Data: { } file } ? File(file.Content, file.ContentType, file.FileName) : Result(result);
    }

    [HttpPut("tax-summary/brokers/{brokerId:guid}")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetBrokerCountry([FromRoute] Guid accountId, [FromRoute] Guid brokerId, [FromBody] SetBrokerCountryInput input,
        CancellationToken cancellationToken)
        => Result(await service.SetBrokerCountryAsync(accountId, brokerId, input, cancellationToken));

    [HttpPut("tax-summary/holdings/{holdingId:guid}")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetSecurity([FromRoute] Guid accountId, [FromRoute] Guid holdingId, [FromBody] SetSecurityTaxInput input,
        CancellationToken cancellationToken)
        => Result(await service.SetSecurityAsync(accountId, holdingId, input, cancellationToken));

    [HttpPut("tax-summary/dividends/{activityId:guid}")]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetDividend([FromRoute] Guid accountId, [FromRoute] Guid activityId, [FromBody] SetDividendTaxInput input,
        CancellationToken cancellationToken)
        => Result(await service.SetDividendAsync(accountId, activityId, input, cancellationToken));

    /// <summary>The securities of the shared list with this ticker: more than one when it exists in several exchanges.</summary>
    [HttpGet("securities")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<SecurityOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Securities([FromRoute] Guid accountId, [FromQuery] string? ticker, CancellationToken cancellationToken)
        => Result(await service.FindSecuritiesAsync(accountId, ticker, cancellationToken));
}
