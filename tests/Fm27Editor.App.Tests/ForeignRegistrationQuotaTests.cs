using Fm27Editor.App;

namespace Fm27Editor.App.Tests;

public sealed class ForeignRegistrationQuotaTests
{
    [Theory]
    [InlineData("Gambia", ForeignQuotaStatus.Exempt)]
    [InlineData("The Gambia", ForeignQuotaStatus.Exempt)]
    [InlineData("Gambian", ForeignQuotaStatus.Exempt)]
    [InlineData("Senegal", ForeignQuotaStatus.Exempt)]
    [InlineData("Maldives", ForeignQuotaStatus.Exempt)]
    [InlineData("Brazil", ForeignQuotaStatus.Counts)]
    [InlineData("South Africa", ForeignQuotaStatus.Counts)]
    [InlineData("Equatorial Guinea", ForeignQuotaStatus.Counts)]
    public void ClassifiesLigue1NationalitiesAgainst2026_27Rules(string nationality, ForeignQuotaStatus expected) =>
        Assert.Equal(expected, ForeignRegistrationQuota.Classify(16, [nationality], complete: true));

    [Fact]
    public void UnknownNationalityIsNotAssumedToBeExempt() =>
        Assert.Equal(ForeignQuotaStatus.Unknown,
            ForeignRegistrationQuota.Classify(16, ["Unknown Nation"], complete: false));

    [Fact]
    public void DoesNotApplyLigue1QuotaToUnsupportedCompetition() =>
        Assert.Equal(ForeignQuotaStatus.UnsupportedLeague,
            ForeignRegistrationQuota.Classify(99, ["Brazil"], complete: true));
}
