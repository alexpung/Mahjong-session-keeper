// Google Identity Services: renders the "Sign in with Google" button and hands the
// credential (a signed ID token) to .NET, which exchanges it with the API.
let loading;

function load() {
    loading ??= new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = "https://accounts.google.com/gsi/client";
        script.async = true;
        script.onload = resolve;
        script.onerror = () => {
            loading = undefined;
            reject(new Error("Couldn't load Google sign-in. Check the connection and try again."));
        };
        document.head.appendChild(script);
    });
    return loading;
}

export async function renderButton(element, clientId, dotnet, locale) {
    await load();
    google.accounts.id.initialize({
        client_id: clientId,
        callback: response => dotnet.invokeMethodAsync("OnCredential", response.credential),
        ux_mode: "popup",
        auto_select: false,
        itp_support: true,
    });
    const width = Math.min(320, Math.max(200, element.clientWidth || 280));
    google.accounts.id.renderButton(element, { theme: "filled_black", size: "large", shape: "pill", text: "signin_with", width, locale });
}

export function forgetSelection() {
    window.google?.accounts?.id?.disableAutoSelect();
}
