namespace Api.Data;

public enum LotState { Open, Paused, Sold, Unsold, Reversed }

public class AuctionLot : ICupRow
{
    public Guid CupId { get; set; }
    public bool Archived { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PlayerId { get; set; }
    public PlayerProfile Player { get; set; } = null!;
    public LotState State { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime EndsAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int Seconds { get; set; }
    public int Remaining { get; set; }
    public Guid? LeaderId { get; set; }
    public int Price { get; set; }
    public List<AuctionBid> Bids { get; set; } = [];
}

public class AuctionBid
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AuctionLotId { get; set; }
    public Guid FranchiseId { get; set; }
    public Franchise Franchise { get; set; } = null!;
    public DateTime At { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int? Ceiling { get; set; }
    public int Amount { get; set; }
}
