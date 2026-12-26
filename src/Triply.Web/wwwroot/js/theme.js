// Fundo claro ou escuro. O cookie é lido pelo servidor (App.razor), que já envia a página com o
// fundo certo: assim não aparece clara por um instante.
const cookie = "triply.theme";

export function isDark() {
    return document.documentElement.dataset.theme === "dark";
}

export function setDark(dark) {
    const secure = location.protocol === "https:" ? "; Secure" : "";
    if (dark) {
        document.documentElement.dataset.theme = "dark";
        document.cookie = `${cookie}=dark; Path=/; Max-Age=31536000; SameSite=Lax${secure}`;
    } else {
        delete document.documentElement.dataset.theme;
        document.cookie = `${cookie}=; Path=/; Max-Age=0; SameSite=Lax${secure}`;
    }
}
