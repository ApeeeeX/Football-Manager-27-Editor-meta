using System.Globalization;
using System.Text;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public enum ForeignQuotaStatus { Exempt, Counts, Unknown, UnsupportedLeague }

public static class ForeignRegistrationQuota
{
    // Charte du football professionnel 2026/27, articles 551–553 and annex 3.
    // The annex lists countries covered by association/cooperation agreements and Samoa.
    static readonly HashSet<string> Exempt = Names("""
        Austria|Belgium|Bulgaria|Croatia|Cyprus|Czechia|Czech Republic|Denmark|Estonia|Finland|France|Germany|Greece|Hungary|Ireland|Republic of Ireland|Italy|Latvia|Lithuania|Luxembourg|Malta|Netherlands|Poland|Portugal|Romania|Slovakia|Slovenia|Spain|Sweden|Iceland|Liechtenstein|Norway|
        Albania|Algeria|Armenia|Azerbaijan|Belarus|Bosnia and Herzegovina|Bosnia & Herzegovina|Georgia|Kazakhstan|Kyrgyzstan|North Macedonia|Macedonia|Morocco|Moldova|Montenegro|Uzbekistan|Russia|San Marino|Serbia|Switzerland|Tunisia|Turkey|Türkiye|Ukraine|
        Angola|Antigua and Barbuda|Bahamas|Belize|Barbados|Benin|Botswana|Burkina Faso|Burkina-Faso|Burundi|Cameroon|Cape Verde|Cabo Verde|Central African Republic|Comoros|Congo|Republic of Congo|Congo Republic|Ivory Coast|Côte d’Ivoire|Cote d'Ivoire|Djibouti|Dominica|East Timor|Timor-Leste|Eritrea|Micronesia|Federated States of Micronesia|Ethiopia|Fiji|Gabon|Gambia|The Gambia|Gambian|Ghana|Grenada|Guinea|Guinean|Guinea-Bissau|Guyana|Haiti|Marshall Islands|Mauritius|Cook Islands|Jamaica|Kenya|Kiribati|Lesotho|Liberia|Madagascar|Malawi|Maldives|Mali|Mauritania|Mozambique|Namibia|Nauru|Niger|Nigeria|Niue|Uganda|Maldives|Palau|Papua New Guinea|DR Congo|Democratic Republic of Congo|Democratic Republic of the Congo|Dominican Republic|Rwanda|Saint Kitts and Nevis|Saint Vincent and the Grenadines|Saint Lucia|Solomon Islands|Samoa|Sao Tome and Principe|Senegal|Seychelles|Sierra Leone|Somalia|Sudan|Suriname|Eswatini|Swaziland|Tanzania|Chad|Togo|Tonga|Trinidad and Tobago|Tuvalu|Vanuatu|Zambia|Zimbabwe
        """);
    static readonly HashSet<string> KnownCountries = CountryNames();

    static string Normalize(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
                b.Append(char.ToUpperInvariant(c));
        return b.ToString();
    }

    static HashSet<string> Names(string names) => names.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(Normalize).ToHashSet(StringComparer.Ordinal);

    static HashSet<string> CountryNames()
    {
        var names = new HashSet<string>(Exempt, StringComparer.Ordinal);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            try
            {
                var region = new RegionInfo(culture.Name);
                names.Add(Normalize(region.EnglishName));
                names.Add(Normalize(region.DisplayName));
            }
            catch (ArgumentException) { }
        }
        foreach (var name in new[] { "USA", "United States", "United States of America", "Brazil", "Argentina", "Japan", "Australia", "Canada", "China" })
            names.Add(Normalize(name));
        return names;
    }

    public static bool Supports(int? competitionId) => competitionId is 16 or 17;
    public static int? Limit(int? competitionId) => competitionId switch { 16 => 4, 17 => 2, _ => null };

    // UK legacy contracts require information unavailable in the player snapshot.
    public static ForeignQuotaStatus Classify(int? competitionId, IEnumerable<string?> nationalities, bool complete)
    {
        if (!Supports(competitionId)) return ForeignQuotaStatus.UnsupportedLeague;
        var names = nationalities.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Normalize(n!)).ToArray();
        if (names.Any(Exempt.Contains)) return ForeignQuotaStatus.Exempt;
        if (!complete || names.Length == 0 || names.Any(n => !KnownCountries.Contains(n) || n is "UNITEDKINGDOM" or "GREATBRITAIN" or "ENGLAND" or "SCOTLAND" or "WALES" or "NORTHERNIRELAND"))
            return ForeignQuotaStatus.Unknown;
        return ForeignQuotaStatus.Counts;
    }
}

public sealed class ForeignQuotaSearchCache
{
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<ulong, ForeignQuotaStatus>> caches = new();

    public IReadOnlyList<PlayerRecord> Find(object source, IEnumerable<PlayerRecord> players, PlayerStatusReader reader, Func<bool> cancelled)
    {
        var cache = caches.GetValue(source, _ => new Dictionary<ulong, ForeignQuotaStatus>());
        var result = new List<PlayerRecord>();
        lock (cache)
        {
            foreach (var player in players)
            {
                if (cancelled()) throw new OperationCanceledException();
                if (!cache.TryGetValue(player.Address, out var status))
                {
                    status = ForeignRegistrationQuota.Classify(player.Division?.Id, [player.Nationality?.DisplayName], false);
                    if (status == ForeignQuotaStatus.Unknown && ForeignRegistrationQuota.Supports(player.Division?.Id))
                    {
                        var details = reader.Read(player);
                        var nations = details.Relationships.Where(r => r.Kind == RelationshipKind.OtherNationality).Select(r => r.Name)
                            .Prepend(player.Nationality?.DisplayName);
                        status = ForeignRegistrationQuota.Classify(player.Division?.Id, nations, details.NationalitiesComplete);
                    }
                    cache[player.Address] = status;
                }
                if (status == ForeignQuotaStatus.Counts) result.Add(player);
            }
        }
        return result;
    }
}
