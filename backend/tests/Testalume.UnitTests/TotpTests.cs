using Testalume.Modules.Identity;

namespace Testalume.UnitTests;

public sealed class TotpTests
{
    // Chave e resultados do apêndice B da RFC 6238, com seis dígitos.
    private const string Key = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(20000000000, "353130")]
    public void Codes_match_the_rfc_6238_vectors(long seconds, string code) =>
        Assert.Equal(seconds / 30, Totp.MatchStep(Key, code, DateTimeOffset.FromUnixTimeSeconds(seconds)));

    [Theory]
    [InlineData(-90, false)]
    [InlineData(-60, true)]
    [InlineData(60, true)]
    [InlineData(90, false)]
    public void Clock_drift_is_limited_to_two_steps(int drift, bool accepted) =>
        Assert.Equal(accepted, Totp.MatchStep(Key, "005924", DateTimeOffset.FromUnixTimeSeconds(1234567890 + drift)) is not null);

    [Theory]
    [InlineData("005924 ")]
    [InlineData("+005924")]
    [InlineData("0005924")]
    [InlineData("5924")]
    [InlineData("٠٠٥٩٢٤")]
    [InlineData("")]
    public void Only_six_ascii_digits_are_accepted(string code) =>
        Assert.Null(Totp.MatchStep(Key, code, DateTimeOffset.FromUnixTimeSeconds(1234567890)));
}
