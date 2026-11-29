namespace Rf4.Ofcm.Api;

public interface IOfcmUiService
{
    bool IsAvailable { get; }
    string StatusMessage { get; }
    void Notify(string message, double durationSeconds = 5);

    // 弹出确认面板（OFCM 叠加层）：用户在超时前点击"确认"时，onConfirmed
    // 在 Unity 主线程被调用；超时或用户取消则不回调。默认 UI 未启用时实现
    // 方可退化为立即回调（无 UI 可询问）。
    void Confirm(string title, string message, Action onConfirmed, double timeoutSeconds = 10);
}
