namespace sk0ya.Loomo.App.ViewModels;

/// <summary>フォルダーツリーの右クリックから頼む、.NET プロジェクト（.csproj／.fsproj）への操作。</summary>
public enum DotNetProjectAction
{
    Build,
    Test,
    Run,
    Debug,
}

/// <summary>フォルダーツリーからの .NET プロジェクト操作の依頼（ShellWindow が受けてソリューション
/// エクスプローラーと同じ経路で実行する）。<paramref name="ProjectPath"/> はプロジェクトファイルの絶対パス。</summary>
public sealed record DotNetProjectActionRequest(
    string ProjectPath,
    DotNetProjectAction Action,
    bool IsTestProject);
