namespace Bingo.Api.Options;

public sealed class BingoOptions
{
    public const string SectionName = "Bingo";

    public string DataDir { get; set; } = "./data";
    public string PublicOrigin { get; set; } = "";
    public string DefaultTimeZone { get; set; } = "Europe/Warsaw";
    public bool AllowRoomCreation { get; set; }
    public int BackupKeep { get; set; } = 14;
    public string AdminUsername { get; set; } = "";
    public string AdminPassword { get; set; } = "";
}
