using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace IMSv3.Web.Components.Communication
{
    public partial class MailPaneDivider : IAsyncDisposable
    {
        private const string MODULE_PATH = "./Pages/Index.razor.js?v=2";
        private ElementReference _divider;
        private IJSObjectReference? _module;
        private DotNetObjectReference<MailPaneDivider>? _selfReference;
        private Task? _initialization;
        private double _ratio = 0.2;
        private bool _initialized;
        private bool _disposed;

        [Inject] private IJSRuntime JS { get; set; } = default!;

        private int SplitPercentage => (int)Math.Round(_ratio * 100);

        protected override Task OnAfterRenderAsync(bool firstRender)
        {
            if (_disposed)
                return Task.CompletedTask;
            return _initialization ??= InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            try
            {
                _module ??= await JS.InvokeAsync<IJSObjectReference>("import", MODULE_PATH);
                if (_disposed)
                    return;
                _selfReference ??= DotNetObjectReference.Create(this);
                await _module.InvokeVoidAsync("initialize", null, _divider, _selfReference, _ratio);
                _initialized = true;
            }
            catch (JSDisconnectedException) { }
            catch (TaskCanceledException) { }
        }

        [JSInvokable]
        public void CommitSplitRatio(double ratio)
        {
            if (_disposed || !double.IsFinite(ratio))
                return;
            _ratio = Math.Clamp(ratio, 0.2, 0.8);
            StateHasChanged();
        }

        public async ValueTask DisposeAsync()
        {
            _disposed = true;
            try
            {
                if (_initialization is not null)
                    await _initialization;
                if (_module is not null)
                {
                    if (_initialized)
                        await _module.InvokeVoidAsync("dispose", _divider);
                    await _module.DisposeAsync();
                }
            }
            catch (JSDisconnectedException) { }
            catch (TaskCanceledException) { }
            finally { _selfReference?.Dispose(); }
        }
    }
}
