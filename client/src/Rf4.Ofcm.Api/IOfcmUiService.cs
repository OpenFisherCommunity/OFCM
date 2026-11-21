namespace Rf4.Ofcm.Api;

public interface IOfcmUiService
{
    bool IsAvailable { get; }
    string StatusMessage { get; }
    void Notify(string message, double durationSeconds = 5);
}