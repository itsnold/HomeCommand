namespace HomeCommandAgent.HomeAgent;

internal interface IClipboardService
{
    string GetText();
    void SetText(string text);
}
