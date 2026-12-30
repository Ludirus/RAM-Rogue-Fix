using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    internal sealed class QuickLoginSession
    {
        public string Code { get; set; }
        public string PrivateKey { get; set; }
        public string ExpiresAt { get; set; }
    }

    internal enum QuickLoginState
    {
        Pending,
        Linked,
        Validated,
        Cancelled,
        Expired
    }

    internal sealed class QuickLoginStatusResult
    {
        public QuickLoginState State { get; set; }
        public string AccountName { get; set; }
    }

    internal static class QuickLogin
    {
        private const string CreateUrl = "https://apis.roblox.com/auth-token-service/v1/login/create";
        private const string StatusUrl = "https://apis.roblox.com/auth-token-service/v1/login/status";
        private const string LoginUrl = "https://auth.roblox.com/v2/login";

        public static async Task<QuickLoginSession> CreateAsync(CancellationToken cancellationToken = default)
        {
            using HttpClient client = CreateClient();
            using HttpResponseMessage response = await PostWithCsrfHandshakeAsync(client, CreateUrl, new { }, cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Roblox couldn't start Quick Login (status {(int)response.StatusCode}).");

            JObject json;

            try { json = JObject.Parse(body); }
            catch { throw new Exception("Unexpected Quick Login answer from Roblox."); }

            string code = json["code"]?.Value<string>()?.Trim();
            string privateKey = json["privateKey"]?.Value<string>()?.Trim();
            string expiresAt = json["expirationTime"]?.Value<string>()?.Trim();

            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(privateKey))
                throw new Exception("Unexpected Quick Login answer from Roblox.");

            return new QuickLoginSession
            {
                Code = code,
                PrivateKey = privateKey,
                ExpiresAt = string.IsNullOrEmpty(expiresAt) ? null : expiresAt
            };
        }

        public static async Task<QuickLoginStatusResult> GetStatusAsync(QuickLoginSession session, CancellationToken cancellationToken = default)
        {
            using HttpClient client = CreateClient();
            using HttpResponseMessage response = await PostWithCsrfHandshakeAsync(client, StatusUrl, new
            {
                code = session.Code,
                privateKey = session.PrivateKey
            }, cancellationToken).ConfigureAwait(false);

            int status = (int)response.StatusCode;
            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (status == 400)
                return new QuickLoginStatusResult { State = QuickLoginState.Expired };

            if (status < 200 || status >= 300)
                throw new Exception($"Roblox returned status {status} while checking Quick Login.");

            JObject json = null;
            try { json = JObject.Parse(body); } catch { }

            string stateText = json?["status"]?.Value<string>();
            string accountName = json?["accountName"]?.Value<string>()?.Trim();

            switch (stateText)
            {
                case "Validated":
                    return new QuickLoginStatusResult { State = QuickLoginState.Validated };
                case "UserLinked":
                    return new QuickLoginStatusResult
                    {
                        State = QuickLoginState.Linked,
                        AccountName = string.IsNullOrEmpty(accountName) ? null : accountName
                    };
                case "Cancelled":
                    return new QuickLoginStatusResult { State = QuickLoginState.Cancelled };
                case "CodeInvalid":
                case "Expired":
                    return new QuickLoginStatusResult { State = QuickLoginState.Expired };
                default:
                    return new QuickLoginStatusResult { State = QuickLoginState.Pending };
            }
        }

        public static async Task<string> RedeemAsync(QuickLoginSession session, CancellationToken cancellationToken = default)
        {
            using HttpClient client = CreateClient();
            using HttpResponseMessage response = await PostWithCsrfHandshakeAsync(client, LoginUrl, new
            {
                ctype = "AuthToken",
                cvalue = session.Code,
                password = session.PrivateKey
            }, cancellationToken).ConfigureAwait(false);

            string token = ExtractRoblosecurity(response);

            if (!string.IsNullOrEmpty(token))
                return token;

            if (HasChallengeHeader(response))
                throw new Exception("Roblox asked for an extra check (like a CAPTCHA) to finish this sign-in. Add the account with Manual Login instead.");

            throw new Exception($"Roblox didn't finish the sign-in (status {(int)response.StatusCode}). Try again with a new code, or use Manual Login.");
        }

        private static HttpClient CreateClient()
        {
            HttpClientHandler handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            };

            return new HttpClient(handler, true)
            {
                Timeout = TimeSpan.FromSeconds(20)
            };
        }

        private static async Task<HttpResponseMessage> PostWithCsrfHandshakeAsync(HttpClient client, string url, object payload, CancellationToken cancellationToken)
        {
            string json = JsonConvert.SerializeObject(payload);

            HttpRequestMessage BuildRequest(string csrfToken)
            {
                HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };

                if (!string.IsNullOrEmpty(csrfToken))
                    request.Headers.TryAddWithoutValidation("X-CSRF-TOKEN", csrfToken);

                return request;
            }

            HttpResponseMessage first = await client.SendAsync(BuildRequest(null), cancellationToken).ConfigureAwait(false);

            if (first.StatusCode != HttpStatusCode.Forbidden)
                return first;

            string csrf = GetHeaderValue(first, "x-csrf-token");

            if (string.IsNullOrEmpty(csrf))
                return first;

            first.Dispose();
            return await client.SendAsync(BuildRequest(csrf), cancellationToken).ConfigureAwait(false);
        }

        private static string GetHeaderValue(HttpResponseMessage response, string headerName)
        {
            if (response.Headers.TryGetValues(headerName, out IEnumerable<string> values))
            {
                string val = values.FirstOrDefault()?.Trim();
                if (!string.IsNullOrEmpty(val))
                    return val;
            }

            return null;
        }

        private static bool HasChallengeHeader(HttpResponseMessage response)
        {
            return response.Headers.Contains("rblx-challenge-type") || response.Headers.Contains("rblx-challenge-id");
        }

        private static string ExtractRoblosecurity(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string> cookies))
                return null;

            foreach (string rawCookie in cookies)
            {
                if (string.IsNullOrEmpty(rawCookie))
                    continue;

                if (rawCookie.StartsWith(".ROBLOSECURITY=", StringComparison.Ordinal))
                {
                    string rest = rawCookie.Substring(".ROBLOSECURITY=".Length);
                    int semi = rest.IndexOf(';');
                    string token = (semi >= 0 ? rest.Substring(0, semi) : rest).Trim();

                    if (!string.IsNullOrEmpty(token))
                        return token;
                }
            }

            return null;
        }
    }
}
