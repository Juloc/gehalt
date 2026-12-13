// stopgap, hand over to base (C-14)
namespace Gehalt.Integrations.Paperless;

/// <summary>
/// Where one call goes and who it speaks for: the address of the Paperless (already normalised, see <see cref="PaperlessAddress.Normalize"/>) and the API token. The reader takes a target per call, so one installation-wide address
/// (Belege) and one address per person (Gehalt) both work. The token is plain here and is never written anywhere: <see cref="ToString"/> hides it.
/// </summary>
public sealed record PaperlessTarget(Uri Address, string Token)
{
    public override string ToString() => $"PaperlessTarget {{ Address = {Address.GetLeftPart(UriPartial.Authority)}, Token = *** }}";

}
