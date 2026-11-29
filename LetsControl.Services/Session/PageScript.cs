using Microsoft.JSInterop;

namespace LetsControl.Services.Session;

public static class PageScript
{
    public static async Task CallAsync(
        this IJSRuntime javaScript,
        string function,
        params object?[] arguments
    )
    {
        try
        {
            await javaScript.InvokeVoidAsync(function, arguments);
        }
        catch (JSDisconnectedException)
        {
            // The Window Is Closing, Its Page Goes With It
        }
    }

    public static async Task<bool> IsConnectedAsync(this IJSRuntime? javaScript)
    {
        // Whether Their Picture Flows, False Once The Page Is Gone
        try
        {
            return javaScript is not null
                && await javaScript.InvokeAsync<bool>("letsControl.connected");
        }
        catch (Exception exception)
            when (exception is JSException or JSDisconnectedException or TaskCanceledException)
        {
            return false;
        }
    }
}
