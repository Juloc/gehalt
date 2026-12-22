using System.Globalization;
using System.Text;
using Base.Ui;

namespace Gehalt.Salary;

/// <summary>Words and numbers in the language of the request, for the parts below: whole euros, per cents with their sign, month names, short days.</summary>
public sealed class Show(TextSet texts)
{
    private readonly FormatSpec _f = texts.Format;

    public string T(string key, params (string Name, string Value)[] values)
    {
        var text = Encoding.UTF8.GetString(texts.Get(key));
        foreach (var (name, value) in values) text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return text;
    }

    private string Number(decimal value, string pattern)
    {
        var s = value.ToString(pattern, CultureInfo.InvariantCulture);
        return s.Replace(",", "\u0001", StringComparison.Ordinal).Replace(".", _f.Decimal, StringComparison.Ordinal).Replace("\u0001", _f.Group, StringComparison.Ordinal);
    }

    public static decimal Whole(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    /// <summary>"3.262 €"; below zero with a minus sign.</summary>
    public string Eur(decimal value) => (Whole(value) < 0 ? "− " : "") + T("sal.eur", ("n", Number(Math.Abs(Whole(value)), "#,##0")));

    /// <summary>What goes off: "− 851 €".</summary>
    public string Minus(decimal value) => "− " + T("sal.eur", ("n", Number(Math.Abs(Whole(value)), "#,##0")));

    /// <summary>"+ 187 €" or "− 9 €".</summary>
    public string Change(decimal value) => (Whole(value) < 0 ? "− " : "+ ") + T("sal.eur", ("n", Number(Math.Abs(Whole(value)), "#,##0")));

    /// <summary>A value as a form field holds it: up to two decimals, thousands grouped.</summary>
    public string Field(decimal value) => Number(value, "#,##0.##");

    public string Percent(decimal value) => _f.Percent.Prefix + Number(Math.Abs(Math.Round(value, 1, MidpointRounding.AwayFromZero)), "0.0") + _f.Percent.Suffix;

    public string SignedPercent(decimal value) => (Math.Round(value, 1, MidpointRounding.AwayFromZero) < 0 ? "− " : "+ ") + Percent(value);

    public string Month(int month) => T("sal.month." + month.ToString(CultureInfo.InvariantCulture));

    public string Day(DateOnly day, DateOnly today)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.ShortDate(b, day, today, _f)]);
    }

    /// <summary>"1. Apr. 2026".</summary>
    public string Long(DateOnly day)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Axis(b, day, _f)]) + " " + day.Year.ToString(CultureInfo.InvariantCulture);
    }

    public string Date(DateOnly day) => _f.Date.Replace("{dd}", day.Day.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{mm}", day.Month.ToString("00", CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{yyyy}", day.Year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}

/// <summary>A part that is made when it is written, in the language of the request (a page's <c>Define</c> has no texts). It adds no element of its own.</summary>
public sealed class Later(Func<Show, IComponent> make) : IComponent
{
    public void Write(ref Html h) => make(new Show(h.Texts)).Write(ref h);
}

/// <summary>Parts one under the other with the usual gap.</summary>
public static class Parts
{
    public static IComponent Stack(params IComponent[] parts) => new El(Tag.Div, parts).Class("stack");

    // an amount never breaks (the base's Money), however long the name beside it is
    public static ValueLine Line(string labelKey, string value) => new(new T(labelKey), new Money(value));

    public static ValueLine Sum(string labelKey, string value) => new(new T(labelKey), new El(Tag.Strong, new Money(value)));
}
