using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>2点比較ダイアログの結果。</summary>
public sealed record ComparePointsResult(GitCompareEndpoint From, GitCompareEndpoint To);
