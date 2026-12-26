namespace Triply.Web.Components.Legal;

/// <summary>
/// Quem é responsável por este servidor do Triply (secção "Legal"). Aparece nos termos e na política
/// de privacidade: o RGPD obriga a dizer quem trata os dados e como o contactar.
/// </summary>
public sealed class LegalOptions
{
    public const string Section = "Legal";

    public string? ResponsibleName { get; set; }
    public string? ContactEmail { get; set; }

    public bool IsComplete => !string.IsNullOrWhiteSpace(ResponsibleName) && !string.IsNullOrWhiteSpace(ContactEmail);
}
