using System.Linq;
using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.Plugin.InternetSource.Magix.Models;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.UI.Dialogs;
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
            == SkyCD.UI.Dialogs.QuestionResult.Yes;

    public IReadOnlyCollection<IPositionedMenuItem> MenuContributions =>
    [
        new PluginMenuItem(SignOutCommand, Text("menu.tools.magix.sign_out", "Sign out of MAGIX"), "Tools") { Run = (_, selection, token) => ExecuteAsync(selection, token) },
    ];

    private async Task ExecuteAsync(IReadOnlyCollection<CatalogItem> selection, CancellationToken cancellationToken)
    {
        var folderId = selection.Count == 1 ? selection.Single().Id : null;
        if (folderId is null || !registered.TryGetValue(folderId, out var registration))
        {
            if (hostApi is { } host)
            {
                await host.NotifyAsync(Text("message.magix.selected_source_required",
                    "Select a MAGIX source folder first."), cancellationToken);
            }

            return;
        }

        if (!await ConfirmAccountActionAsync(
                Text("dialog.magix.sign_out.title", "Sign out of MAGIX"),
                Text("dialog.magix.sign_out.question", "Sign out of the selected account? Imported catalog entries will remain.")))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (registered.TryGetValue(folderId, out var selected) && ReferenceEquals(selected, registration))
        {
            await SignOutAsync(registration.AccountId, cancellationToken);
            foreach (var (id, account) in registered)
            {
                if (account.AccountId == registration.AccountId)
                {
                    await PersistSessionAsync(id, null, cancellationToken);
                }
            }
        }
    }
}
