using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    internal sealed class CdpClient : IDisposable
    {
        public const string BrowserDidNotOpenMessage = "The browser did not open in time. Check your antivirus and firewall, or install Chrome/Edge.";

        private const string LoginUserHook = @"(function () {
  if (window.__ramLoginHook) { return; }
  window.__ramLoginHook = true;
  var watched = /\/v2\/(login|signup)/;
  var remember = function (text) {
    try {
      var body = JSON.parse(text);
      var user = body && body.user;
      if (user && user.id) {
        localStorage.setItem('__ramLoginUser', JSON.stringify({ id: user.id, name: user.name || '', at: Date.now() }));
      }
    } catch (ignored) {}
  };
  var addressOf = function (input) {
    if (!input) { return ''; }
    if (typeof input === 'string') { return input; }
    return String(input.url || input.href || input);
  };
  if (typeof window.fetch === 'function') {
    var plainFetch = window.fetch;
    window.fetch = function (input) {
      var address = addressOf(input);
      return plainFetch.apply(this, arguments).then(function (response) {
        if (watched.test(address)) {
          response.clone().text().then(remember, function () {});
        }
        return response;
      });
    };
  }
  var plainOpen = XMLHttpRequest.prototype.open;
  var plainSend = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.open = function (verb, address) {
    this.__ramAddress = addressOf(address);
    return plainOpen.apply(this, arguments);
  };
  XMLHttpRequest.prototype.send = function () {
    var request = this;
    if (watched.test(request.__ramAddress || '')) {
      request.addEventListener('load', function () {
        try { remember(request.responseText); } catch (ignored) {}
      });
    }
    return plainSend.apply(this, arguments);
  };
})();";

        private const string ReadLoginUserScript = "localStorage.getItem('__ramLoginUser')";
        private const string ReadLoginPasswordScript = "(function () { var field = document.querySelector('#login-password') || document.querySelector('#signup-password'); return field ? field.value : null; })()";
        private const string HideWebdriverScript = "Object.defineProperty(Object.getPrototypeOf(navigator), 'webdriver', { get: function () { return undefined; }, configurable: true });";
        private const string NoPasskeyScript = @"(function () {
  try {
    Object.defineProperty(window, 'PublicKeyCredential', { value: undefined, configurable: true, writable: true });
  } catch (e) {}
  try {
    var creds = navigator.credentials;
    if (!creds) return;
    var refuse = function () {
      return Promise.reject(new DOMException('Passkeys are turned off in this window.', 'NotAllowedError'));
    };
    var create = creds.create ? creds.create.bind(creds) : null;
    var get = creds.get ? creds.get.bind(creds) : null;
    creds.create = function (options) { return options && options.publicKey ? refuse() : create(options); };
    creds.get = function (options) { return options && options.publicKey ? refuse() : get(options); };
  } catch (e) {}
})();";


        private readonly ClientWebSocket Socket;
        private readonly SemaphoreSlim SendLock = new SemaphoreSlim(1, 1);
        private long LastId;

        private CdpClient(ClientWebSocket socket)
        {
            Socket = socket;
        }

        public static async Task<CdpClient> ConnectAsync(int port, CancellationToken cancellationToken = default)
        {
            using var handler = new HttpClientHandler { UseProxy = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
            string listingUrl = $"http://127.0.0.1:{port}/json";
            string socketUrl = null;

            for (int attempt = 0; attempt < 40; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (attempt > 0)
                    await Task.Delay(100, cancellationToken).ConfigureAwait(false);

                try
                {
                    string json = await http.GetStringAsync(listingUrl).ConfigureAwait(false);
                    JArray targets = JArray.Parse(json);
                    JToken pageTarget = targets.FirstOrDefault(t => t["type"]?.Value<string>() == "page" && !string.IsNullOrEmpty(t["webSocketDebuggerUrl"]?.Value<string>()));

                    if (pageTarget != null)
                    {
                        socketUrl = pageTarget["webSocketDebuggerUrl"].Value<string>();
                        break;
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(socketUrl))
                throw new Exception("Could not attach to the browser.");

            ClientWebSocket socket = new ClientWebSocket();

            using (CancellationTokenSource connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connectTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                await socket.ConnectAsync(new Uri(socketUrl), connectTimeout.Token).ConfigureAwait(false);
            }

            CdpClient client = new CdpClient(socket);

            try { await client.SendAsync("Network.enable", new { }, cancellationToken).ConfigureAwait(false); } catch { }

            return client;
        }

        public async Task<JToken> SendAsync(string method, object parameters = null, CancellationToken cancellationToken = default)
        {
            await SendLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                long id = ++LastId;
                string payload = JsonConvert.SerializeObject(new { id, method, @params = parameters ?? new { } });
                byte[] bytes = Encoding.UTF8.GetBytes(payload);

                using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(20));

                    await Socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, timeout.Token).ConfigureAwait(false);

                    byte[] buffer = new byte[16384];

                    while (true)
                    {
                        using MemoryStream ms = new MemoryStream();
                        WebSocketReceiveResult result;

                        do
                        {
                            result = await Socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token).ConfigureAwait(false);

                            if (result.MessageType == WebSocketMessageType.Close)
                                throw new Exception("Browser connection closed.");

                            if (result.Count > 0)
                                ms.Write(buffer, 0, result.Count);
                        }
                        while (!result.EndOfMessage);

                        if (result.MessageType != WebSocketMessageType.Text)
                            continue;

                        string text = Encoding.UTF8.GetString(ms.ToArray());
                        JObject message;

                        try { message = JObject.Parse(text); }
                        catch { continue; }

                        if (message["id"]?.Value<long>() != id)
                            continue;

                        if (message["error"] != null)
                            throw new Exception(message["error"]["message"]?.Value<string>() ?? "Browser command failed.");

                        return message["result"] ?? new JObject();
                    }
                }
            }
            finally
            {
                SendLock.Release();
            }
        }

        public async Task<JToken> EvalAsync(string expression, CancellationToken cancellationToken = default)
        {
            JToken result = await SendAsync("Runtime.evaluate", new
            {
                expression,
                returnByValue = true,
                awaitPromise = true
            }, cancellationToken).ConfigureAwait(false);

            return result["result"]?["value"];
        }

        public async Task NavigateAsync(string url, CancellationToken cancellationToken = default)
        {
            JToken result = await SendAsync("Page.navigate", new { url }, cancellationToken).ConfigureAwait(false);
            string errorText = result["errorText"]?.Value<string>();

            if (!string.IsNullOrEmpty(errorText))
                throw new Exception($"The page did not load: {errorText}");
        }

        public async Task WatchLoginResponseAsync(CancellationToken cancellationToken = default)
        {
            try { await SendAsync("Page.enable", new { }, cancellationToken).ConfigureAwait(false); } catch { }
            await SendAsync("Page.addScriptToEvaluateOnNewDocument", new { source = LoginUserHook }, cancellationToken).ConfigureAwait(false);
            try { await EvalAsync(LoginUserHook, cancellationToken).ConfigureAwait(false); } catch { }
        }

        public async Task InjectStealthAsync(CancellationToken cancellationToken = default)
        {
            try { await SendAsync("Page.enable", new { }, cancellationToken).ConfigureAwait(false); } catch { }
            string script = HideWebdriverScript + "\n" + NoPasskeyScript;
            await SendAsync("Page.addScriptToEvaluateOnNewDocument", new { source = script }, cancellationToken).ConfigureAwait(false);
        }

        public async Task AddScriptOnNewDocumentAsync(string source, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(source))
                return;

            try { await SendAsync("Page.enable", new { }, cancellationToken).ConfigureAwait(false); } catch { }
            await SendAsync("Page.addScriptToEvaluateOnNewDocument", new { source }, cancellationToken).ConfigureAwait(false);
        }

        public async Task DeleteRoblosecurityAsync(string domain, CancellationToken cancellationToken = default)
        {
            await SendAsync("Network.deleteCookies", new { name = ".ROBLOSECURITY", domain, path = "/" }, cancellationToken).ConfigureAwait(false);
        }

        public async Task SetRoblosecurityAsync(string value, string domain, double? expires = null, CancellationToken cancellationToken = default)
        {
            var result = await SendAsync("Network.setCookie", new
            {
                name = ".ROBLOSECURITY",
                value,
                domain,
                path = "/",
                secure = true,
                httpOnly = true,
                sameSite = "None",
                expires
            }, cancellationToken).ConfigureAwait(false);

            if (result["success"]?.Value<bool>() == false)
                throw new InvalidOperationException("Chromium could not restore this session.");
        }

        public async Task<string> GetRoblosecurityAsync(CancellationToken cancellationToken = default)
        {
            JToken result = await SendAsync("Network.getCookies", new { urls = new[] { "https://www.roblox.com/" } }, cancellationToken).ConfigureAwait(false);
            JArray cookies = result["cookies"] as JArray;

            if (cookies == null)
                return null;

            foreach (JToken cookie in cookies)
            {
                if (cookie["name"]?.Value<string>() == ".ROBLOSECURITY")
                {
                    string val = cookie["value"]?.Value<string>();

                    if (!string.IsNullOrEmpty(val))
                        return val;
                }
            }

            return null;
        }

        public async Task<int> LoginPageStatusAsync(bool checkHandoff = false)
        {
            var status = await EvalAsync(@"(function () {
                var entry = performance.getEntriesByType('navigation')[0];
                var code = entry && entry.responseStatus || 0;
                if (code >= 400 && code < 500) return code;
                var text = (document.body && document.body.innerText || '').trim().toLowerCase();
                if (/verify you['\u2019]re human/.test(text)) return text.includes('please try again') ? -2 : -1;
                if (text === 'priority shed') return 503;
                if (text.indexOf('upstream connect error') === 0) return 504;
                if (document.readyState === 'loading' || location.href === 'about:blank') return 0;
                if (CHECK_HANDOFF && (document.querySelector('#login-username, #login-password') ||
                    /two-step verification|2-step verification|enter the code/i.test(text))) return 0;
                return code || 200;
            })()".Replace("CHECK_HANDOFF", checkHandoff ? "true" : "false")).ConfigureAwait(false);
            return status?.Value<int>() ?? 0;
        }

        public async Task<bool> WaitForSelectorAsync(string selector, int attempts = 40, CancellationToken cancellationToken = default)
        {
            string probe = $"document.querySelector({JsonConvert.SerializeObject(selector)}) ? true : false";

            for (int i = 0; i < attempts; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (i > 0)
                    await Task.Delay(300, cancellationToken).ConfigureAwait(false);

                try
                {
                    JToken val = await EvalAsync(probe, cancellationToken).ConfigureAwait(false);

                    if (val != null && val.Type == JTokenType.Boolean && val.Value<bool>())
                        return true;
                }
                catch (Exception ex) when (MeansDisconnected(ex.Message))
                {
                    return false;
                }
                catch { }
            }

            return false;
        }

        public async Task<bool> FillLoginAsync(string username, string password, CancellationToken cancellationToken = default)
        {
            int streak = 0;
            bool filledOnce = false;

            for (int attempt = 0; attempt < 60; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (attempt > 0)
                    await Task.Delay(300, cancellationToken).ConfigureAwait(false);

                string script = BuildLoginFillLookScript(username, password, !filledOnce);
                JToken answer;

                try
                {
                    answer = await EvalAsync(script, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (MeansDisconnected(ex.Message))
                {
                    return false;
                }
                catch
                {
                    continue;
                }

                string text = answer?.Value<string>();

                if (text == "blocked") return true;
                if (string.IsNullOrEmpty(text))
                    continue;

                string[] parts = text.Split(',');

                if (parts.Length != 2)
                    continue;

                string userState = parts[0];
                string passState = parts[1];

                if (userState == "filled" || userState == "ours" || passState == "filled" || passState == "ours")
                    filledOnce = true;

                if (userState == "other" || passState == "other")
                    return false;

                if (userState == "ours" && passState == "ours")
                {
                    streak++;

                    if (streak >= 2)
                    {
                        int status = await LoginPageStatusAsync().ConfigureAwait(false);
                        if (status < 0) return true;
                        if (status == 0) continue;
                        if (status >= 400) return false;
                        var result = await EvalAsync(BuildLoginSubmitScript(username, password), cancellationToken).ConfigureAwait(false);
                        if (result?.Value<bool>() == true) return true;
                    }
                }
                else
                {
                    streak = 0;
                }
            }

            return streak >= 2;
        }

        public async Task<(long Id, string Name)?> ReadLoginUserAsync(long sinceMs, CancellationToken cancellationToken = default)
        {
            for (int i = 0; i < 8; i++)
            {
                if (i > 0)
                    await Task.Delay(250, cancellationToken).ConfigureAwait(false);

                try
                {
                    JToken stored = await EvalAsync(ReadLoginUserScript, cancellationToken).ConfigureAwait(false);
                    string raw = stored?.Value<string>();

                    if (string.IsNullOrEmpty(raw))
                        continue;

                    JObject record = JObject.Parse(raw);
                    long id = record["id"]?.Value<long>() ?? 0;
                    long at = record["at"]?.Value<long>() ?? 0;
                    string name = record["name"]?.Value<string>() ?? string.Empty;

                    if (id > 0 && at >= sinceMs)
                        return (id, name);
                }
                catch { }
            }

            return null;
        }

        public async Task<string> ReadPasswordFieldAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                JToken value = await EvalAsync(ReadLoginPasswordScript, cancellationToken).ConfigureAwait(false);
                string password = value?.Value<string>();
                return string.IsNullOrEmpty(password) ? null : password;
            }
            catch
            {
                return null;
            }
        }

        public async Task CloseBrowserAsync()
        {
            try { await SendAsync("Browser.close", new { }).ConfigureAwait(false); return; }
            catch (Exception ex) when (MeansDisconnected(ex.Message)) { return; }
            catch { }

            try { await SendAsync("Page.close", new { }).ConfigureAwait(false); }
            catch { }
        }

        public static bool MeansDisconnected(string error)
        {
            if (string.IsNullOrEmpty(error))
                return false;

            string lower = error.ToLowerInvariant();
            return lower.Contains("connection closed") || lower.Contains("connection lost") || lower.Contains("aborted");
        }

        private static string BuildLoginSubmitScript(string username, string password)
        {
            return $@"(function () {{
  var user = document.querySelector('#login-username');
  var pass = document.querySelector('#login-password');
  if (!user || !pass || user.value !== {JsonConvert.SerializeObject(username)} ||
      pass.value !== {JsonConvert.SerializeObject(password)}) return false;
  var button = document.querySelector('#login-button') ||
    (pass.form && pass.form.querySelector('button[type=submit]'));
  if (!button || button.matches(':disabled, [aria-disabled=true]') ||
      !button.getClientRects().length || document.querySelector('[role=dialog], dialog[open]')) return false;
  button.click();
  return true;
}})()";
        }

        private static string BuildLoginFillLookScript(string username, string password, bool overwrite)
        {
            string userJson = JsonConvert.SerializeObject(username ?? string.Empty);
            string passJson = JsonConvert.SerializeObject(password ?? string.Empty);
            string overwriteLiteral = overwrite ? "true" : "false";

            return $@"(function () {{
  if (document.querySelector('[role=dialog], dialog[open]') ||
      /verify you['\u2019]re human/i.test(document.body.innerText)) return 'blocked';
  var look = function (selector, text) {{
    var field = document.querySelector(selector);
    if (!field) {{ return 'missing'; }}
    if (field.value === text) {{ return 'ours'; }}
    if (field.value !== '' && !{overwriteLiteral}) {{ return 'other'; }}
    field.focus();
    var described = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value');
    described.set.call(field, text);
    field.dispatchEvent(new Event('input', {{ bubbles: true }}));
    field.dispatchEvent(new Event('change', {{ bubbles: true }}));
    return 'filled';
  }};
  return look('#login-username', {userJson}) + ',' + look('#login-password', {passJson});
}})()";
        }

        public void Dispose()
        {
            try { Socket.Dispose(); } catch { }
            SendLock.Dispose();
        }
    }
}
