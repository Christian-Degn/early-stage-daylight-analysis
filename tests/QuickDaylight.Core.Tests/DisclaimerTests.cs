using QuickDaylight.Core;

namespace QuickDaylight.Core.Tests;

public class DisclaimerTests
{
    [Fact]
    public void Text_matches_brief()
    {
        Assert.Equal("Indledende dagslysanalyse – ikke dokumentation", Disclaimer.Text);
    }
}
