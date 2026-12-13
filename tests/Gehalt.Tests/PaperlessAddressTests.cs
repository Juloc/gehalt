using System.Net;
using Gehalt.Integrations.Paperless;
using Gehalt.Paperless;

namespace Gehalt.Tests;

/// <summary>Where a Paperless may be: https anywhere that is allowed, plain http only inside a private network, never this machine, link-local or metadata addresses, judged on what a name resolves to.</summary>
public class PaperlessAddressTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("::1")]
    [InlineData("169.254.169.254")]
    [InlineData("fe80::1")]
    [InlineData("fd00:ec2::254")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("224.0.0.1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("64:ff9b::a9fe:a9fe")]
    public void These_addresses_are_never_allowed_not_even_over_https(string address)
    {
        var ip = IPAddress.Parse(address);

        Assert.False(PaperlessAddress.Allowed(ip));
        Assert.Empty(PaperlessAddress.Judge([ip], plain: false));
        Assert.Empty(PaperlessAddress.Judge([ip], plain: true));
    }

    [Theory]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.9")]
    [InlineData("172.31.255.1")]
    [InlineData("192.168.1.20")]
    [InlineData("fd12:3456::1")]
    [InlineData("::ffff:192.168.1.20")]
    public void A_private_address_may_be_reached_over_plain_http_and_over_https(string address)
    {
        var ip = IPAddress.Parse(address);

        Assert.Single(PaperlessAddress.Judge([ip], plain: true));
        Assert.Single(PaperlessAddress.Judge([ip], plain: false));
    }

    [Theory]
    [InlineData("93.184.216.34")]
    [InlineData("8.8.8.8")]
    [InlineData("172.32.0.1")]
    [InlineData("2606:4700::1111")]
    public void A_public_address_is_reached_over_https_only(string address)
    {
        var ip = IPAddress.Parse(address);

        Assert.Single(PaperlessAddress.Judge([ip], plain: false));
        Assert.Empty(PaperlessAddress.Judge([ip], plain: true));
    }

    [Fact]
    public void A_name_that_resolves_to_several_addresses_connects_only_to_the_allowed_ones()
    {
        var mixed = new[] { IPAddress.Parse("169.254.169.254"), IPAddress.Parse("10.0.0.7"), IPAddress.Parse("127.0.0.1") };

        Assert.Equal(new[] { IPAddress.Parse("10.0.0.7") }, PaperlessAddress.Judge(mixed, plain: true));
    }

    [Theory]
    [InlineData("https://paperless.example.com", "https://paperless.example.com/")]
    [InlineData("  https://paperless.example.com/docs  ", "https://paperless.example.com/docs/")]
    [InlineData("https://paperless.example.com:8443/?x=1#top", "https://paperless.example.com:8443/")]
    [InlineData("http://192.168.1.20:8000", "http://192.168.1.20:8000/")]
    [InlineData("http://10.0.0.5/paperless", "http://10.0.0.5/paperless/")]
    [InlineData("https://93.184.216.34/", "https://93.184.216.34/")]
    [InlineData("http://paperless/", "http://paperless/")]       // a name is judged when the connection is made, on what it resolves to
    public void A_good_address_is_kept_with_a_slash_at_its_end_and_without_query_or_fragment(string input, string expected) =>
        Assert.Equal(expected, PaperlessAddress.Normalize(input)?.AbsoluteUri);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("paperless.example.com")]
    [InlineData("ftp://paperless.example.com/")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:pass@paperless.example.com/")]
    [InlineData("http://127.0.0.1:8000/")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("http://localhost:8000/")]
    [InlineData("https://paperless.localhost/")]
    [InlineData("http://[::1]:8000/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("https://169.254.169.254/")]
    [InlineData("http://[fd00:ec2::254]/")]
    [InlineData("http://93.184.216.34/")]
    [InlineData("http://8.8.8.8:8000/")]
    public void A_bad_address_is_refused_before_anything_is_stored(string? input) => Assert.Null(PaperlessAddress.Normalize(input));

    [Theory]
    [InlineData("loopback.invalid", "127.0.0.1", "http")]
    [InlineData("loopback.invalid", "127.0.0.1", "https")]
    [InlineData("metadata.invalid", "169.254.169.254", "https")]
    [InlineData("metadata6.invalid", "fd00:ec2::254", "https")]
    [InlineData("public.invalid", "93.184.216.34", "http")]
    public async Task The_connection_judges_what_a_name_resolves_to_and_refuses_before_anything_is_sent(string host, string resolvesTo, string scheme)
    {
        PaperlessAddress.TestResolve.Value = name => name == host ? [IPAddress.Parse(resolvesTo)] : throw new InvalidOperationException("an unexpected name: " + name);
        try
        {
            using var client = new PaperlessClient(TimeProvider.System);
            var target = new PaperlessTarget(new Uri($"{scheme}://{host}:8123/"), "tok-test");

            var result = await client.TestAsync(target, default);

            Assert.False(result.Ok);
            Assert.Equal(PaperlessCodes.AddressNotAllowed, result.Error!.Code);
        }
        finally { PaperlessAddress.TestResolve.Value = null; }
    }
}

/// <summary>What a person's patterns do: the defaults find the usual names of payslips and contracts, a wrong pattern is refused, and a pattern that runs away is no match.</summary>
public class PaperlessPatternsTests
{
    private static readonly PaperlessName[] Types =
    [
        new(1, "Lohnabrechnung"), new(2, "Rechnung"), new(3, "Gehaltsabrechnung"), new(4, "Arbeitsvertrag"), new(5, "Vertragsänderung"), new(6, "Verdienstabrechnung 2026"), new(7, "Entgeltabrechnung"), new(8, "Mietvertrag"), new(9, "Abrechnung"),
    ];

    [Fact]
    public void The_defaults_find_the_names_of_payslips_and_of_contracts_and_nothing_else()
    {
        var d = PaperlessPatterns.Default;

        Assert.Equal(new long[] { 1, 3, 6, 7 }, PaperlessPatterns.Match(d.PayslipTypes, Types).ToArray());
        Assert.Equal(new long[] { 4, 5 }, PaperlessPatterns.Match(d.ContractTypes, Types).ToArray());
    }

    [Fact]
    public void An_empty_pattern_matches_nothing_so_no_filter_can_show_every_document()
    {
        Assert.Empty(PaperlessPatterns.Match("", Types));
        Assert.Empty(PaperlessPatterns.Match("   ", Types));
        Assert.Empty(PaperlessPatterns.Match("(unclosed", Types));
    }

    [Fact]
    public void A_pattern_that_cannot_be_compiled_or_is_empty_or_too_long_names_its_field()
    {
        var v = new Base.Core.Validator();
        new PaperlessPatterns("(unclosed", "", new string('x', PaperlessPatterns.MaxText + 1)).Check(v);

        var fields = v.Error!.Fields!;
        Assert.Equal("invalid", fields["query.payslipTypes"]);
        Assert.Equal("required", fields["query.contractTypes"]);
        Assert.Equal("invalid", fields["query.text"]);
        Assert.Null(PaperlessPatterns.Compile(new string('a', PaperlessPatterns.MaxPattern + 1)));
    }

    [Fact]
    public void A_pattern_that_runs_away_is_stopped_by_its_time_limit_and_is_no_match()
    {
        var text = new string('a', 40) + "!";

        Assert.Empty(PaperlessPatterns.Match("^(a+)+$", [new(1, text)]));
    }

    [Fact]
    public void What_is_stored_comes_back_and_a_damaged_value_gives_the_defaults()
    {
        var mine = new PaperlessPatterns("lohn", "vertrag", "2026");

        Assert.Equal(mine, PaperlessPatterns.FromJson(mine.ToJson()));
        Assert.Equal(PaperlessPatterns.Default, PaperlessPatterns.FromJson("{broken"));
        Assert.Equal(PaperlessPatterns.Default, PaperlessPatterns.FromJson("""{"payslipTypes":"(","contractTypes":"x"}"""));
        Assert.Contains("\"payslipTypes\"", mine.ToJson());
    }
}
