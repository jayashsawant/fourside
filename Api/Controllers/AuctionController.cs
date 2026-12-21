using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/auction"), ResponseCache(NoStore = true)]
public class AuctionController(AuctionService auction) : ControllerBase
{
    [HttpGet]
    public Task<AuctionView> Read() => auction.Read();

    [HttpGet("live")]
    public Task<AuctionView> Live() => auction.Read(live: true);

    [HttpGet("history")]
    public Task<AuctionHistory> History(int page = 1) => auction.History(page);

    [HttpGet("photo/{id:guid}")]
    public async Task<IActionResult> Photo(Guid id)
    {
        var photo = await auction.Photo(id);
        return File(photo.Bytes, photo.ContentType);
    }

    [Authorize(Roles = Roles.Admin), HttpGet("players")]
    public Task<List<Candidate>> Players() => auction.Candidates();

    [Authorize(Roles = Roles.Admin), HttpPost("start")]
    public Task Start(StartLot request) => auction.Start(request);

    [Authorize(Roles = Roles.Admin), HttpPost("{operation}")]
    public Task Control(string operation, LotCommand request) =>
        operation is "pause" or "resume" or "close" ? auction.Change(operation, request)
            : throw new RequestError("Unknown auction action.");

    [Authorize(Roles = Roles.Owner), HttpGet("team")]
    public Task<Guid?> Team() => auction.OwnerTeam(Guid.Parse(User.FindFirst("sub")!.Value));

    [Authorize(Roles = Roles.Owner), HttpPost("bid")]
    public Task Bid(LotCommand request) =>
        auction.Change("bid", request, Guid.Parse(User.FindFirst("sub")!.Value));
}
