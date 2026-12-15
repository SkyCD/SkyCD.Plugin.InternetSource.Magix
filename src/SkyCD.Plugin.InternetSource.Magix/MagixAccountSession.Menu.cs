using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Capabilities.Ui;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SkyCD.UI.Dialogs;

namespace SkyCD.Plugin.InternetSource.Magix;

public sealed partial class MagixAccountSession
{
    private const string SignOutCommand = "magix.source.sign_out";

    internal Func<string, string, Task<bool>> ConfirmAccountActionAsync { get; init; } = async (title, question) =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime &&
        await Dispatcher.UIThread.InvokeAsync(() => QuestionDialog.AskAsync(title, question, icon: QuestionIcon.Question))
            == QuestionResult.Yes;

    public IReadOnlyCollection<MenuContribution> GetMenuContributions() =>
    [
        new(SignOutCommand, Text("menu.tools.magix.sign_out", "Sign out of MAGIX"), "Tools"),
    ];

    public MenuCommandConfirmation? GetMenuConfirmation(string commandId, MenuCommandContext context) =>
        commandId == SignOutCommand && context.Properties?.GetValueOrDefault("EntryId") is { } folderId &&
        registered.ContainsKey(folderId)
            ? new MenuCommandConfirmation(
                Text("dialog.magix.sign_out.title", "Sign out of MAGIX"),
                Text("dialog.magix.sign_out.question", "Sign out of the selected account? Imported catalog entries will remain."))
            : null;

    public async Task ExecuteMenuCommandAsync(string commandId, MenuCommandContext context,
        CancellationToken cancellationToken = default)
    {
        if (commandId != SignOutCommand)
        {
            return;
        }

        var folderId = context.Properties?.GetValueOrDefault("EntryId");
        if (folderId is null || !registered.TryGetValue(folderId, out var registration))
        {
            if (context.HostApi is { } host)
            {
                await host.NotifyAsync(Text("message.magix.selected_source_required",
                    "Select a MAGIX source folder first."), cancellationToken);
            }

            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (context.ConfirmationGranted && registered.TryGetValue(folderId, out var selected) &&
            ReferenceEquals(selected.Token, registration.Token))
        {
            await SignOutAsync(registration.AccountId, cancellationToken);
        }
    }
}
