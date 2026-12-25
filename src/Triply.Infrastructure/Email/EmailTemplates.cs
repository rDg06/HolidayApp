using System.Text.Encodings.Web;

namespace Triply.Infrastructure.Email;

/// <summary>Os emails do Triply. O nome é escrito pela pessoa, por isso vai sempre codificado no HTML.</summary>
internal static class EmailTemplates
{
    public static EmailMessage ConfirmEmail(string to, string name, string link) => Build(to, name,
        subject: "Confirma o teu email",
        text: "Falta só confirmares o teu email para poderes publicar viagens e comentar no Triply.",
        button: "Confirmar email", link,
        note: "O link é válido durante 24 horas. Se não criaste uma conta no Triply, ignora este email.");

    public static EmailMessage ResetPassword(string to, string name, string link) => Build(to, name,
        subject: "Escolhe uma password nova",
        text: "Recebemos um pedido para mudar a password da tua conta no Triply.",
        button: "Escolher password nova", link,
        note: "O link é válido durante 1 hora e só funciona uma vez. Se não fizeste este pedido, ignora este email: a tua password não muda.");

    public static EmailMessage ConfirmEmailChange(string to, string name, string link) => Build(to, name,
        subject: "Confirma o teu email novo",
        text: "Pediste para usar este email na tua conta do Triply. Confirma-o para fazermos a mudança.",
        button: "Usar este email", link,
        note: "O link é válido durante 24 horas. Se não fizeste este pedido, ignora este email.");

    public static EmailMessage EmailChangeRequested(string to, string name, string link) => Build(to, name,
        subject: "Pedido para mudar o email da tua conta",
        text: "Alguém com a tua password pediu para mudar o email da tua conta no Triply. O email só muda quando o endereço novo for confirmado.",
        button: "Não fui eu", link,
        note: "Se foste tu, não tens de fazer nada. Se não foste, escolhe já uma password nova: isso cancela o pedido.");

    public static EmailMessage PasswordChanged(string to, string name, string link) => Build(to, name,
        subject: "A tua password foi alterada",
        text: "A password da tua conta no Triply foi alterada agora mesmo. As sessões que estavam abertas noutros dispositivos terminam dentro de um minuto.",
        button: "Não fui eu", link,
        note: "Se foste tu, não tens de fazer nada. Se não foste, escolhe já uma password nova.");

    private static EmailMessage Build(string to, string name, string subject, string text, string button, string link, string note)
    {
        static string E(string value) => HtmlEncoder.Default.Encode(value);

        var plain = $"""
            Olá {name},

            {text}

            {button}: {link}

            {note}

            Triply
            """;

        var html = $"""
            <!DOCTYPE html>
            <html lang="pt-PT">
            <body style="margin:0;padding:24px;background:#FAFAF7;font-family:system-ui,-apple-system,'Segoe UI',Roboto,sans-serif;color:#1B241F;">
              <div style="max-width:480px;margin:0 auto;padding:28px;background:#FFFFFF;border:1px solid #E2E5DD;border-radius:16px;">
                <p style="margin:0 0 20px;font-size:20px;font-weight:800;color:#273D32;">Triply</p>
                <p style="margin:0 0 12px;">Olá {E(name)},</p>
                <p style="margin:0 0 20px;">{E(text)}</p>
                <p style="margin:0 0 20px;"><a href="{E(link)}" style="display:inline-block;padding:12px 20px;border-radius:12px;background:#273D32;color:#FFFFFF;font-weight:600;text-decoration:none;">{E(button)}</a></p>
                <p style="margin:0;font-size:13px;color:#66706A;">{E(note)}</p>
              </div>
            </body>
            </html>
            """;

        return new EmailMessage(to, subject, plain, html);
    }
}
