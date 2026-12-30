using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace IMSv3.Web.Components.Communication
{
    public partial class MailBody : IAsyncDisposable
    {
        private const string MODULE_PATH = "./scripts/mailBody.js";
        [Inject] private IJSRuntime JS { get; set; } = default!;
        [Parameter] public string Html { get; set; } = string.Empty;
        private ElementReference _frame;
        private Task<IJSObjectReference>? _moduleTask;
        private string? _rendered;
        private bool _disposed;

        protected override async Task OnAfterRenderAsync(bool firstRender)
        {
            if (_disposed || _rendered == Html)
                return;
            string html = Html;
            try
            {
                _moduleTask ??= JS.InvokeAsync<IJSObjectReference>("import", MODULE_PATH).AsTask();
                IJSObjectReference module = await _moduleTask;
                if (_disposed || html != Html)
                    return;
                await module.InvokeVoidAsync("render", _frame, html);
                _rendered = html;
            }
            catch (JSDisconnectedException)
            {
            }
            catch (TaskCanceledException)
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            _disposed = true;
            if (_moduleTask is null)
                return;
            try
            {
                IJSObjectReference module = await _moduleTask;
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
            catch (TaskCanceledException)
            {
            }
        }
    }
}
