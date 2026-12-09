namespace AlphaCheck.Core;

public sealed record SonyModelSpec(
    string Id,
    string Name,
    string Series,
    string Sensor,
    string Tag9050,
    int? RatedShutter,
    string ShutterKind
)
{
    public string Tag9050Display => Tag9050 == "none" ? "Elektronik" : $"Tag9050{Tag9050}";
    public string RatedDisplay => RatedShutter.HasValue ? $"{RatedShutter.Value:N0} jepretan" : "Tidak dipublikasikan";
}

public static class SonyModels
{
    // Official Sony shutter ratings are listed only where Sony published a figure.
    public static readonly IReadOnlyList<SonyModelSpec> Catalog =
    [
        new("ILCE-1M2", "Sony Alpha 1 II (A1 II)", "Full Frame", "Full Frame 50.1 MP", "d", 500000, "Mekanis + Elektronik"),
        new("ILCE-1", "Sony Alpha 1 (A1)", "Full Frame", "Full Frame 50.1 MP", "c", 500000, "Mekanis + Elektronik"),
        new("ILCE-9M3", "Sony Alpha 9 III (A9 III)", "Full Frame", "Full Frame 24.6 MP Global", "none", null, "Global Electronic Only"),
        new("ILCE-9M2", "Sony Alpha 9 II (A9 II)", "Full Frame", "Full Frame 24.2 MP", "b", 500000, "Mekanis + Elektronik"),
        new("ILCE-9", "Sony Alpha 9 (A9)", "Full Frame", "Full Frame 24.2 MP", "b", 500000, "Mekanis + Elektronik"),

        new("ILCE-7M5", "Sony Alpha 7 V (A7 V)", "Full Frame", "Full Frame", "d", null, "Mekanis + Elektronik"),
        new("ILCE-7M4", "Sony Alpha 7 IV (A7 IV)", "Full Frame", "Full Frame 33 MP", "c", 200000, "Mekanis + Elektronik"),
        new("ILCE-7M3", "Sony Alpha 7 III (A7 III)", "Full Frame", "Full Frame 24.2 MP", "b", 200000, "Mekanis + Elektronik"),
        new("ILCE-7M2", "Sony Alpha 7 II (A7 II)", "Full Frame", "Full Frame 24.3 MP", "a", 200000, "Mekanis + Elektronik"),
        new("ILCE-7", "Sony Alpha 7 (A7)", "Full Frame", "Full Frame 24.3 MP", "a", 200000, "Mekanis + Elektronik"),

        new("ILCE-7RM6", "Sony Alpha 7R VI (A7R VI)", "Full Frame", "Full Frame", "d", null, "Mekanis + Elektronik"),
        new("ILCE-7RM5", "Sony Alpha 7R V (A7R V)", "Full Frame", "Full Frame 61 MP", "c", 500000, "Mekanis + Elektronik"),
        new("ILCE-7RM4A", "Sony Alpha 7R IVA (A7R IVA)", "Full Frame", "Full Frame 61 MP", "b", 500000, "Mekanis + Elektronik"),
        new("ILCE-7RM4", "Sony Alpha 7R IV (A7R IV)", "Full Frame", "Full Frame 61 MP", "b", 500000, "Mekanis + Elektronik"),
        new("ILCE-7RM3A", "Sony Alpha 7R IIIA (A7R IIIA)", "Full Frame", "Full Frame 42.4 MP", "b", 500000, "Mekanis + Elektronik"),
        new("ILCE-7RM3", "Sony Alpha 7R III (A7R III)", "Full Frame", "Full Frame 42.4 MP", "b", 500000, "Mekanis + Elektronik"),
        new("ILCE-7RM2", "Sony Alpha 7R II (A7R II)", "Full Frame", "Full Frame 42.4 MP", "b", 500000, "Mekanis + Elektronik"),
        new("ILCE-7R", "Sony Alpha 7R (A7R)", "Full Frame", "Full Frame 36.4 MP", "a", 200000, "Mekanis + Elektronik"),

        new("ILCE-7SM3", "Sony Alpha 7S III (A7S III)", "Full Frame", "Full Frame 12.1 MP", "c", 500000, "Mekanis + Elektronik"),
        new("ILCE-7SM2", "Sony Alpha 7S II (A7S II)", "Full Frame", "Full Frame 12.2 MP", "b", 500000, "Mekanis + Elektronik"),
        new("ILCE-7S", "Sony Alpha 7S (A7S)", "Full Frame", "Full Frame 12.2 MP", "a", 200000, "Mekanis + Elektronik"),
        new("ILCE-7CR", "Sony Alpha 7CR (A7CR)", "Full Frame", "Full Frame 61 MP", "d", null, "Mekanis (EFCS) + Elektronik"),
        new("ILCE-7CM2", "Sony Alpha 7C II (A7C II)", "Full Frame", "Full Frame 33 MP", "d", null, "Mekanis (EFCS) + Elektronik"),
        new("ILCE-7C", "Sony Alpha 7C (A7C)", "Full Frame", "Full Frame 24.2 MP", "b", 200000, "Mekanis (EFCS) + Elektronik"),

        new("ILME-FX3", "Sony FX3", "Cinema FX", "Full Frame 12.1 MP", "c", null, "Mekanis + Elektronik"),
        new("ILME-FX3A", "Sony FX3A", "Cinema FX", "Full Frame 12.1 MP", "c", null, "Mekanis + Elektronik"),
        new("ILME-FX2", "Sony FX2", "Cinema FX", "Full Frame 33 MP", "d", null, "Mekanis + Elektronik"),
        new("ILME-FX30", "Sony FX30", "Cinema FX", "APS-C 26 MP", "none", null, "Elektronik Saja (Tanpa Rana Mekanis)"),

        new("ZV-E1", "Sony ZV-E1", "Vlog ZV", "Full Frame 12.1 MP", "d", null, "Elektronik Saja (Tanpa Rana Mekanis)"),
        new("ZV-E10M2", "Sony ZV-E10 II", "Vlog ZV", "APS-C 26 MP", "d", null, "Elektronik Saja (Tanpa Rana Mekanis)"),
        new("ZV-E10", "Sony ZV-E10", "Vlog ZV", "APS-C 24.2 MP", "b", null, "Mekanis + Elektronik"),

        new("ILCE-6700", "Sony Alpha 6700 (A6700)", "APS-C", "APS-C 26 MP", "d", null, "Mekanis + Elektronik"),
        new("ILCE-6600", "Sony Alpha 6600 (A6600)", "APS-C", "APS-C 24.2 MP", "b", 200000, "Mekanis + Elektronik"),
        new("ILCE-6500", "Sony Alpha 6500 (A6500)", "APS-C", "APS-C 24.2 MP", "b", 200000, "Mekanis + Elektronik"),
        new("ILCE-6400", "Sony Alpha 6400 (A6400)", "APS-C", "APS-C 24.2 MP", "b", 200000, "Mekanis + Elektronik"),
        new("ILCE-6300", "Sony Alpha 6300 (A6300)", "APS-C", "APS-C 24.2 MP", "b", 100000, "Mekanis + Elektronik"),
        new("ILCE-6100", "Sony Alpha 6100 (A6100)", "APS-C", "APS-C 24.2 MP", "b", null, "Mekanis + Elektronik"),
        new("ILCE-6000", "Sony Alpha 6000 (A6000)", "APS-C", "APS-C 24.3 MP", "a", 100000, "Mekanis + Elektronik"),
        new("ILCE-5100", "Sony Alpha 5100 (A5100)", "APS-C", "APS-C 24.3 MP", "a", null, "Mekanis + Elektronik"),
        new("ILCE-5000", "Sony Alpha 5000 (A5000)", "APS-C", "APS-C 20.1 MP", "a", null, "Mekanis + Elektronik"),
        new("ILCE-3500", "Sony Alpha 3500 (A3500)", "APS-C", "APS-C 20.1 MP", "a", null, "Mekanis"),
        new("ILCE-3000", "Sony Alpha 3000 (A3000)", "APS-C", "APS-C 20.1 MP", "a", null, "Mekanis"),

        new("NEX-7", "Sony NEX-7", "NEX", "APS-C 24.3 MP", "a", null, "Mekanis"),
        new("NEX-6", "Sony NEX-6", "NEX", "APS-C 16.1 MP", "a", null, "Mekanis"),
        new("NEX-5T", "Sony NEX-5T", "NEX", "APS-C 16.1 MP", "a", null, "Mekanis"),
        new("NEX-5R", "Sony NEX-5R", "NEX", "APS-C 16.1 MP", "a", null, "Mekanis"),
        new("NEX-5N", "Sony NEX-5N", "NEX", "APS-C 16.1 MP", "a", null, "Mekanis"),
        new("NEX-3N", "Sony NEX-3N", "NEX", "APS-C 16.1 MP", "a", null, "Mekanis"),
        new("NEX-F3", "Sony NEX-F3", "NEX", "APS-C 16.1 MP", "a", null, "Mekanis"),
    ];

    private static readonly Dictionary<string, SonyModelSpec> ById =
        Catalog.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

    public static SonyModelSpec? Find(string? rawModel)
    {
        if (string.IsNullOrWhiteSpace(rawModel)) return null;
        var clean = rawModel.Trim().ToUpperInvariant();
        if (ById.TryGetValue(clean, out var exact)) return exact;
        if (clean.EndsWith('A') && ById.TryGetValue(clean[..^1], out var baseHit)) return baseHit;
        return Catalog.FirstOrDefault(m => clean.StartsWith(m.Id, StringComparison.OrdinalIgnoreCase));
    }
}
