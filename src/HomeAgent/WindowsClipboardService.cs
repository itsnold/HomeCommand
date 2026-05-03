using System.Windows.Forms;

namespace HomeCommandAgent.HomeAgent;

internal sealed class WindowsClipboardService : IClipboardService
{
    public string GetText() => RunSta(() => Clipboard.ContainsText() ? Clipboard.GetText() : "");

    public void SetText(string text) => RunSta(() =>
    {
        Clipboard.SetText(text);
        return true;
    });

    private static T RunSta<T>(Func<T> action)
    {
        T? result = default;
        Exception? exception = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                exception = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (exception is not null)
        {
            throw exception;
        }

        return result!;
    }
}
