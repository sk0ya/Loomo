using System.IO;
using System.Reflection;
using System.Windows;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.Settings;

namespace ViewHarness.Scenes;

/// <summary>Work Items（サイドバー）のサインインの帯（2026-11-22）。実物の <see cref="WorkItemsView"/> と
/// <see cref="WorkItemsViewModel"/>。設定・トークンの置き場は一時フォルダー（%APPDATA%・%LOCALAPPDATA% の Loomo には書かない）。
/// 組織 URL は届かない名前（.invalid）なので問い合わせは届かない。PAT はこの PC の値を読むだけ（書かない）。
/// サインイン済み・受け付けられなかった状態は、実際には Entra へ行かないと作れないので VM の中の値を差し替えて撮る。</summary>
public sealed class WorkItemsScene : IScene
{
    private WorkItemsViewModel? _vm;
    private AzureDevOpsSignIn? _signIn;

    public string Name => "work-items";
    public string Description => "Work Items のサインインの帯（未サインイン・PAT の予備・受け付けられない・設定欄のアカウント）";
    public Size Size => new(320, 520);

    public FrameworkElement Build()
    {
        var temp = Path.Combine(Path.GetTempPath(), "loomo-vh-work-items");
        Directory.CreateDirectory(temp);
        var settings = new LoomoSettings();
        settings.AzureDevOps.OrganizationUrl = "https://example.invalid/org";
        settings.AzureDevOps.Project = "Sample";
        _signIn = new AzureDevOpsSignIn(Path.Combine(temp, "msal"));
        _vm = new WorkItemsViewModel(settings, new SettingsStore(Path.Combine(temp, "settings.json")),
            new AzureDevOpsPatStore(), _signIn, new AzureDevOpsWorkItemClient());
        _ = _vm.RefreshCommand.ExecuteAsync(null);
        return new WorkItemsView { DataContext = _vm };
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("pat-fallback", () => { Set("_usingPat", true); Set("_checkedSignIn", true); _vm!.ErrorText = ""; Notify(); }),
        new SceneStep("rejected", () =>
        {
            SetAccount("someone.with.a.long.name@contoso-engineering.example.com");
            Set("_signInRejected", true);
            _vm!.ErrorText = "Azure DevOps が HTTP 401 Unauthorized を返しました: TF400813: The user is not authorized to access this resource.";
            Notify();
        }),
        new SceneStep("signed-in-settings", () =>
        {
            Set("_signInRejected", false);
            _vm!.ErrorText = "";
            _vm.IsSettingsVisible = true;
            Notify();
        }),
    ];

    private void Set(string field, object value)
        => typeof(WorkItemsViewModel).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(_vm, value);

    private void SetAccount(string account)
        => typeof(AzureDevOpsSignIn).GetProperty(nameof(AzureDevOpsSignIn.Account))!.SetValue(_signIn, account);

    private void Notify()
        => typeof(WorkItemsViewModel).GetMethod("NotifySignInChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(_vm, null);
}
