using Microsoft.AspNetCore.Components;
using ScheduleMaker.Web.Services;

namespace ScheduleMaker.Web.Shared
{
    /// <summary>
    /// Base class for every component that renders translated text: it supplies <see cref="Prefs"/>
    /// and repaints the component when the viewer changes language or theme.
    /// </summary>
    /// <remarks>
    /// <b>Why this exists.</b> Blazor skips re-rendering a child component whose parameters are
    /// definitely unchanged (<c>ParameterView.DefinitelyEquals</c>), and a routed page has no
    /// parameters at all — so `MainLayout` re-rendering does <i>not</i> re-render the page sitting in
    /// its <c>@Body</c>. Without this subscription the header switched language while the page under
    /// it stayed in the old one until the next navigation.
    /// <para>
    /// <see cref="OnInitialized"/> is sealed and <see cref="IDisposable.Dispose"/> implemented
    /// explicitly so the subscription cannot be lost by a derived component overriding them: use the
    /// <see cref="OnInitializedCore"/> / <see cref="DisposeCore"/> hooks instead, and do not add
    /// <c>@implements IDisposable</c> to a component that inherits this.
    /// </para>
    /// </remarks>
    public abstract class LocalizedComponentBase : ComponentBase, IDisposable
    {
        [Inject]
        protected UiPreferences Prefs { get; set; } = default!;

        protected sealed override void OnInitialized()
        {
            Prefs.Changed += Repaint;
            OnInitializedCore();
        }

        /// <summary>Override instead of <c>OnInitialized</c>.</summary>
        protected virtual void OnInitializedCore()
        {
        }

        /// <summary>Override instead of implementing <see cref="IDisposable"/>.</summary>
        protected virtual void DisposeCore()
        {
        }

        void IDisposable.Dispose()
        {
            Prefs.Changed -= Repaint;
            DisposeCore();
        }

        private void Repaint() => InvokeAsync(StateHasChanged);
    }
}
