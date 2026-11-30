using System.Windows.Markup;

// XAML（Loomo.App）から App 層の型を引くための名前空間 URI。名前空間 sk0ya.Loomo.App.* の型は
// Parts・領域ごとのプロジェクト・Logic に分かれて置かれるので、XAML ではアセンブリ名を書かずに URI で引く
// （型をプロジェクト間で移しても XAML を直さなくて済む）。App 層のどのプロジェクトもこのファイルを持つ。
[assembly: XmlnsDefinition("urn:sk0ya-loomo-app:Services", "sk0ya.Loomo.App.Services")]
[assembly: XmlnsDefinition("urn:sk0ya-loomo-app:ViewModels", "sk0ya.Loomo.App.ViewModels")]
[assembly: XmlnsDefinition("urn:sk0ya-loomo-app:Views", "sk0ya.Loomo.App.Views")]
[assembly: XmlnsDefinition("urn:sk0ya-loomo-app:Converters", "sk0ya.Loomo.App.Converters")]
