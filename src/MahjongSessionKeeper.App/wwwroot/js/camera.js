// Starts and stops the device camera for a <video> element.
// Called from Blazor through IJSObjectReference (see Pages/Home.razor).

let stream = null;

export async function start(video) {
    if (!window.isSecureContext) {
        throw new Error("The camera needs a secure (HTTPS) connection.");
    }
    if (!navigator.mediaDevices?.getUserMedia) {
        throw new Error("This browser does not support camera access.");
    }

    stop(video);

    try {
        stream = await navigator.mediaDevices.getUserMedia({
            audio: false,
            video: {
                facingMode: { ideal: "environment" }, // rear camera on phones
                width: { ideal: 1920 },
                height: { ideal: 1080 }
            }
        });
    } catch (err) {
        throw new Error(describe(err));
    }

    video.srcObject = stream;
    await video.play();
}

export function stop(video) {
    if (stream) {
        stream.getTracks().forEach(t => t.stop());
        stream = null;
    }
    if (video) {
        video.srcObject = null;
    }
}

function describe(err) {
    switch (err?.name) {
        case "NotAllowedError":
        case "SecurityError":
            return "Camera permission was denied. Allow camera access for this site in your browser settings, then try again.";
        case "NotFoundError":
        case "OverconstrainedError":
            return "No camera was found on this device.";
        case "NotSupportedError":
            return "This browser cannot open the camera here. Try another browser.";
        case "NotReadableError":
        case "AbortError":
            return "The camera is being used by another app. Close it, then try again.";
        default:
            return err?.message || "Unknown error.";
    }
}
