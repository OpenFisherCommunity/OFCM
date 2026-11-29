using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class UnavailableOfcmUiService : IOfcmUiService
{
    public static UnavailableOfcmUiService Instance { get; } = new();
    private UnavailableOfcmUiService() { }

    public bool IsAvailable => false;
    public string StatusMessage => "No OFCM UI service is attached.";
    public void Notify(string message, double durationSeconds = 5) { }
    public void Confirm(string title, string message, Action onConfirmed, double timeoutSeconds = 10) { }
}
