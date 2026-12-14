namespace PT2Tests;

public class LocTests
{
    [Fact]
    public void EnglishIsTheDefaultAndPortugueseIsTranslated()
    {
        var old = Loc.Culture.Name;
        try
        {
            Loc.SetLanguage("en-US");
            Assert.Equal("Select the Data folder first.", Loc.T("Select the Data folder first."));
            Loc.SetLanguage("pt-BR");
            Assert.Equal("Selecione a pasta Data primeiro.", Loc.T("Select the Data folder first."));
            Assert.Equal("Carregando raça TFH…", Loc.F("Loading race {0}…", "TFH"));
            Assert.Equal("not translated", Loc.T("not translated"));   // a missing key falls back to the English text
        }
        finally { Loc.SetLanguage(old); }
    }
}
