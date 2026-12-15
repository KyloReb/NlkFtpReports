namespace NlkFtpReports.Models;

/// <summary>
/// Issuing-bank details for one BIN prefix, normalized from the BancNet
/// "BIN RANGES" sheet into Data/bins.csv by tools/build-bins.ps1.
/// </summary>
public class BinInfo
{
    /// <summary>First 6 digits of the BIN (fewer when the source lists a shorter prefix).</summary>
    public string Bin { get; set; } = "";

    public string Bank { get; set; } = "";
    public string Mnemonic { get; set; } = "";
    public string CardName { get; set; } = "";
    public string CardType { get; set; } = "";

    /// <summary>Source table the row came from (BancNet, Expressnet, HSBC, UnionPay).</summary>
    public string Section { get; set; } = "";
}
