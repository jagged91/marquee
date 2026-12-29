using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using Playnite.SDK.Models;

namespace Universal.Playnite
{
    /// <summary>The value converters Playnite offers to extensions by name. Panels that ask for one fail to load without it.</summary>
    sealed class Converter : IValueConverter
    {
        readonly Func<object, object, object> to, from; bool twoWay;
        Converter(Func<object, object, object> to, Func<object, object, object> from = null) { this.to = to; this.from = from; }
        public object Convert(object v, Type t, object p, CultureInfo c) => twoWay ? Number(v, t) : to(v, p);
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => twoWay ? Number(v, t) : from == null ? Binding.DoNothing : from(v, p);

        static object Number(object v, Type t) => v == null ? null : t.IsEnum ? Enum.ToObject(t, v) : v is Enum ? System.Convert.ChangeType(v, Enum.GetUnderlyingType(v.GetType())) : null;
        static object Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
        static bool Is(object v) => v is bool b && b;
        static bool Turned(object p) => p as string == "Inverted";
        static bool Same(object v, object p) => v != null && p != null && (v.Equals(p) || v.ToString() == p.ToString());
        static string Text(object v) => v as string;
        static string Join(object v, string by) => v is string s ? s : v is IEnumerable e ? string.Join(by, e.Cast<object>()) : "" + v;
        static string Day(DateTime d) => d.ToString("d");

        static string Time(object v, object p)
        {
            var s = v == null ? 0UL : System.Convert.ToUInt64(v); var m = s / 60; var h = m / 60;
            if (s == 0) return Texts.Get("LOCPlayedNone"); if (s < 60) return string.Format(Texts.Get("LOCPlayedSeconds"), s); if (m < 60) return string.Format(Texts.Get("LOCPlayedMinutes"), m);
            return Is(p) && h >= 24 ? string.Format(Texts.Get("LOCPlayedDays"), h / 24, h % 24, m % 60) : string.Format(Texts.Get("LOCPlayedHours"), h, m % 60);
        }
        static string Size(object v)
        {
            if (v == null) return ""; double n = System.Convert.ToUInt64(v); var u = 0; while (n >= 1024 && u < 4) { n /= 1024; u++; }
            return n.ToString(u == 0 ? "0" : "0.##") + " " + new[] { "B", "KB", "MB", "GB", "TB" }[u];
        }
        static object Picture(object v)
        {
            if (!(v is string s) || s.Length == 0) return DependencyProperty.UnsetValue; if (!s.Contains("://") && !File.Exists(s)) return DependencyProperty.UnsetValue;
            try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(s); b.EndInit(); return b; } catch { return DependencyProperty.UnsetValue; }
        }

        public static IEnumerable<KeyValuePair<string, object>> All()
        {
            var l = new Dictionary<string, object> { ["True"] = true, ["False"] = false, ["DesignWidth"] = 1920d, ["DesignHeight"] = 1080d };
            void Add(string name, Func<object, object, object> to, Func<object, object, object> from = null) => l[name + "Converter"] = new Converter(to, from);
            Add("BooleanToVisibility", (v, p) => Show(Is(v)), (v, p) => v is Visibility x && x == Visibility.Visible);
            Add("BooleanToHidden", (v, p) => Is(v) ? Visibility.Visible : Visibility.Hidden);
            Add("InvertedBooleanToVisibility", (v, p) => Show(!Is(v)));
            Add("InvertableBooleanToVisibility", (v, p) => Show(v is bool b && b != Turned(p)));
            Add("InvertedBoolen", (v, p) => !Is(v), (v, p) => !Is(v));
            Add("BoolToAutoWidth", (v, p) => Is(v) ? double.NaN : 0d);
            Add("BoolToYesNo", (v, p) => Texts.Get(Is(v) ? "LOCYesLabel" : "LOCNoLabel"));
            Add("OpacityBool", (v, p) => v is bool b && b != Is(p) ? 1d : 0.5, (v, p) => v is double d && d > 0.5);
            Add("EnumToBoolean", (v, p) => Same(v, p), (v, p) => Is(v) ? p : Binding.DoNothing);
            Add("EnumToVisibility", (v, p) => Show(Same(v, p)));
            l["BidirectionalEnumAndNumberConverter"] = new Converter(null) { twoWay = true };
            Add("NullToBool", (v, p) => v != null);
            Add("NullToVisibility", (v, p) => Show(v != null));
            Add("NullToDependencyPropertyUnset", (v, p) => v ?? DependencyProperty.UnsetValue);
            Add("StringNullOrEmptyToBool", (v, p) => string.IsNullOrEmpty(Text(v)) == Turned(p));
            Add("StringNullOrEmptyToVisibility", (v, p) => Show(string.IsNullOrEmpty(Text(v)) == Turned(p)));
            Add("StringToUpperCase", (v, p) => Text(v)?.ToUpper());
            Add("ICollectionNullOrEmptyToVisibility", (v, p) => Show(v is ICollection c && c.Count > 0));
            Add("IntToVisibility", (v, p) => Show(Same(v, p)));
            Add("InvertedIntToVisibility", (v, p) => Show(!Same(v, p)));
            Add("ObjectEqualityToBool", (v, p) => Equals(v, p), (v, p) => Is(v) ? p : Binding.DoNothing);
            Add("InvertedObjectEqualityToBool", (v, p) => !Equals(v, p), (v, p) => Is(v) ? Binding.DoNothing : p);
            Add("ObjectEqualityToVisibility", (v, p) => Show(Equals(v, p)));
            Add("InvertedObjectEqualityToVisibility", (v, p) => Show(!Equals(v, p)));
            Add("ObjectToString", (v, p) => v?.ToString());
            Add("DockToString", (v, p) => v?.ToString());
            Add("StrechToString", (v, p) => v?.ToString());
            Add("SortingOrderToString", (v, p) => v?.ToString());
            Add("ListToString", (v, p) => Join(v, p as string ?? ", "));
            Add("Negate", (v, p) => v is bool b && !b, (v, p) => v is bool b && !b);
            Add("PlayTimeToString", Time);
            Add("DateTimeToLastPlayed", (v, p) => v is DateTime d ? Day(d) : Texts.Get("LOCNever"));
            Add("NullableDateToString", (v, p) => v is DateTime d ? Day(d) : "");
            Add("ReleaseDateToString", (v, p) => v is ReleaseDate d ? d.Month != null && d.Day != null ? Day(d.Date) : d.Serialize() : "");
            Add("NullableUlongBytesSizeToString", (v, p) => Size(v));
            Add("ImageStringToImage", (v, p) => Picture(v)); Add("IconToImageSource", (v, p) => Picture(v)); l["ImageStringToImageConverterCached"] = l["ImageStringToImageConverter"];
            return l;
        }
    }
}
