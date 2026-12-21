using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/owner/franchise")]
[Authorize(Roles = Roles.Owner)]
public class OwnerController(FranchiseService service) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirst("sub")!.Value);

    [HttpGet]
    public Task<FranchiseDto> Get() => service.ForOwner(UserId);

    [HttpPut]
    public Task<FranchiseDto> Update(OwnerEdit request) => service.ForOwner(UserId, request);
}
