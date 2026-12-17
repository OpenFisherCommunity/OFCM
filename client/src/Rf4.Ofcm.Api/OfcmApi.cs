namespace Rf4.Ofcm.Api;

public static class OfcmApi
{
    public const string ProductName = "OFCM";
    public const string ProductFullName = "OpenFisherCommunityMods";
    public const string CurrentVersion = "0.9.0";

    public static Version ParsedVersion { get; } = new(0, 9, 0);
}
