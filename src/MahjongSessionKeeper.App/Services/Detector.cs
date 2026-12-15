using MahjongSessionKeeper.Domain.Recognition;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace MahjongSessionKeeper.App.Services;

/// <summary>Result of running the tile detector on a photo (shape matches wwwroot/js/detector.js).</summary>
public sealed class DetectionResult
{
    public string PhotoUrl { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int ElapsedMs { get; set; }
    public List<DetectionBox> Detections { get; set; } = [];

    public IReadOnlyList<Detection> ToDetections() =>
        Detections.Select(d => new Detection(d.Label, d.Confidence, d.X, d.Y, d.Width, d.Height)).ToList();
}

public sealed class DetectionBox
{
    public string Label { get; set; } = "";
    public double Confidence { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>Wraps wwwroot/js/detector.js. One instance per app; the model loads once.</summary>
public sealed class Detector(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? module;

    private Task<IJSObjectReference> Module => module ??= js.InvokeAsync<IJSObjectReference>("import", "./js/detector.js").AsTask();

    /// <summary>Downloads and prepares the model (first call only).</summary>
    public async Task InitAsync() => await (await Module).InvokeVoidAsync("init");

    public async Task<DetectionResult> DetectVideoAsync(ElementReference video) =>
        await (await Module).InvokeAsync<DetectionResult>("detectVideo", video);

    public async Task<DetectionResult> DetectFileInputAsync(ElementReference input) =>
        await (await Module).InvokeAsync<DetectionResult>("detectFileInput", input);

    public async ValueTask DisposeAsync()
    {
        if (module is { IsCompletedSuccessfully: true })
        {
            try
            {
                await module.Result.InvokeVoidAsync("releasePhoto");
                await module.Result.DisposeAsync();
            }
            catch (JSDisconnectedException) { }
        }
    }
}
