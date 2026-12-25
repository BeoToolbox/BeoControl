using Foundation;

using WebKit;

namespace BeoControlMaui
{
    /// <summary>
    /// Receives messages the page posts to <c>window.webkit.messageHandlers.beocontrol</c>
    /// ("open-setup", "close-setup"), the same channel as in the Linux WebKit host.
    /// </summary>
    internal sealed class HostMessageHandler(Action<string> onMessage) : NSObject, IWKScriptMessageHandler
    {
        public static void Attach(WKWebView webView, Action<string> onMessage) =>
            webView.Configuration.UserContentController.AddScriptMessageHandler(new HostMessageHandler(onMessage), "beocontrol");

        public void DidReceiveScriptMessage(WKUserContentController userContentController, WKScriptMessage message)
        {
            if (message.Body is NSString text)
                onMessage(text.ToString());
        }
    }
}
