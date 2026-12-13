using System.IO;
using System.Reflection;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Settings;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 設定の項目はどれも、変えて保存したら読み直しても同じ値になる。settings.json へは <c>PersistedSettings</c> という写しを通すので、
/// 項目を足すときに写しへの足し忘れが起きやすい（2026-12-13 に 19 項目が、設定画面で切り替えても再起動で戻っていた）。
/// 単純な型（bool・int・double・string・enum）を、<see cref="LoomoSettings"/> と、その下の設定のまとまり 1 段まで見る。
/// </summary>
public class SettingsRoundTripTests
{
    /// <summary>わざと保存しない、または保存のとき形を変える項目（理由を添えて足す）。</summary>
    private static readonly HashSet<string> NotRoundTripped =
    [
    ];

    [Fact]
    public void すべての単純な項目が保存して読み直せる()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-settings.json");
        try
        {
            var changed = new LoomoSettings();
            var expected = new List<(string Name, Func<LoomoSettings, object?> Read, object? Value)>();
            foreach (var (name, owner, property) in SimpleProperties(changed))
            {
                if (NotRoundTripped.Contains(name)) continue;
                // 比率（0〜1 の外は読み込みで捨てる）は範囲の中の値で見る。
                var value = property.Name.EndsWith("Ratio", StringComparison.Ordinal)
                    ? 0.5
                    : Changed(property.PropertyType, property.GetValue(owner));
                if (value is null) continue;
                property.SetValue(owner, value);
                expected.Add((name, s => Read(s, name), value));
            }

            var store = new SettingsStore(path);
            store.Save(changed);
            var reloaded = new LoomoSettings();
            store.Load(reloaded);

            var lost = expected.Where(e => !Equals(e.Read(reloaded), e.Value)).Select(e => e.Name).ToList();
            Assert.True(lost.Count == 0, "保存されない設定: " + string.Join(", ", lost));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static IEnumerable<(string Name, object Owner, PropertyInfo Property)> SimpleProperties(LoomoSettings settings)
    {
        foreach (var property in Settable(typeof(LoomoSettings)))
        {
            if (IsSimple(property.PropertyType))
                yield return (property.Name, settings, property);
            else if (property.PropertyType.Namespace == typeof(LoomoSettings).Namespace && property.PropertyType.IsClass
                     && property.GetValue(settings) is { } group)
                foreach (var inner in Settable(property.PropertyType).Where(p => IsSimple(p.PropertyType)))
                    yield return ($"{property.Name}.{inner.Name}", group, inner);
        }
    }

    private static object? Read(LoomoSettings settings, string name)
    {
        object? current = settings;
        foreach (var part in name.Split('.'))
            current = current!.GetType().GetProperty(part)!.GetValue(current);
        return current;
    }

    private static IEnumerable<PropertyInfo> Settable(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0);

    private static bool IsSimple(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t == typeof(bool) || t == typeof(int) || t == typeof(double) || t == typeof(string) || t.IsEnum;
    }

    /// <summary>既定と違う、もっともらしい値。作れなければ null（その項目は見ない）。</summary>
    private static object? Changed(Type type, object? current)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t == typeof(bool)) return !(current as bool? ?? false);
        if (t == typeof(int)) return (current as int? ?? 0) + 3;
        if (t == typeof(double)) return (current as double? ?? 0) + 7;
        if (t == typeof(string)) return (current as string) + "x";
        if (t.IsEnum)
        {
            var values = Enum.GetValues(t);
            foreach (var v in values)
                if (!Equals(v, current)) return v;
        }
        return null;
    }
}
