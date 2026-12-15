using MahjongSessionKeeper.App.Services;
using Microsoft.AspNetCore.Components;

namespace MahjongSessionKeeper.App.Components;

/// <summary>
/// Base of every component (see _Imports.razor): gives it <see cref="L"/>, and re-renders it when the
/// language changes, through a cascading value set in App.razor, so nothing on screen is lost.
/// </summary>
public abstract class LocalizedComponent : ComponentBase
{
    [Inject] protected Lang L { get; set; } = default!;

    [CascadingParameter(Name = nameof(Language))] public Language Language { get; set; }
}
