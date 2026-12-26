using System.ComponentModel;
using System.Windows;

namespace Obrez;

/// Вопросы внутри окна: чтобы правки не пропали случайно.
public partial class MainWindow
{
    enum Choice { Yes, No, Cancel }
    TaskCompletionSource<Choice>? _answer;
    bool _closeNow;

    bool Asking => _answer != null;
    public bool HasUnsaved => _edit != _clean;

    void SetUpAsk()
    {
        AskYesButton.Click += (_, _) => Answer(Choice.Yes);
        AskNoButton.Click += (_, _) => Answer(Choice.No);
        AskCancelButton.Click += (_, _) => Answer(Choice.Cancel);
        Closing += OnClosingAsk;
    }

    void Answer(Choice c)
    {
        var a = _answer;
        _answer = null;
        Ask.Visibility = Visibility.Collapsed;
        a?.TrySetResult(c);
    }

    Task<Choice> AskAsync(string title, string text, string yes, string no, bool cancel)
    {
        Pause();
        AskTitle.Text = title;
        AskText.Text = text;
        AskYesButton.Content = yes;
        AskNoButton.Content = no;
        AskCancelButton.Visibility = Vis(cancel);
        Ask.Visibility = Visibility.Visible;
        _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        return _answer.Task;
    }

    /// Можно ли расстаться с текущими правками: сохранены, не нужны или их нет.
    async Task<bool> MayDiscard()
    {
        if (!HasUnsaved) return true;
        return await AskAsync(S.AskSave, S.AskSaveText, S.AskYes, S.AskNo, true) switch
        {
            Choice.Yes => await PickSave(),
            Choice.No => true,
            _ => false,
        };
    }

    public async Task<bool> OpenSafely(string path) => await MayDiscard() && await OpenFile(path);

    async void OnClosingAsk(object? sender, CancelEventArgs e)
    {
        if (_closeNow) return;
        if (Asking) { e.Cancel = true; return; }
        bool saving = _job != null && _edit != null && BusyText.Text == S.Exporting;
        if (!saving && !HasUnsaved) return;
        e.Cancel = true;        // окно закроем сами, когда получим ответ
        bool close = saving
            ? await AskAsync(S.AskStop, S.AskStopText, S.AskWait, S.AskAbort, false) == Choice.No
            : await MayDiscard();
        if (!close) return;
        _closeNow = true;
        Close();
    }
}
