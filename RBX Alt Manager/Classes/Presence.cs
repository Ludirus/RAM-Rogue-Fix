#pragma warning disable CS8632
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RestSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    public static class Presence
    {
        public static Dictionary<UserPresenceType, Color> Colors = new Dictionary<UserPresenceType, Color> {
            { UserPresenceType.Online, Color.FromArgb(255, 0, 162, 255) },
            { UserPresenceType.InGame, Color.FromArgb(255, 2, 183, 87) },
            { UserPresenceType.InStudio, Color.FromArgb(255, 70, 41, 216) }
        };

        public static RestClient PresenceClient = new RestClient("https://presence.roblox.com/");

        public static async Task UpdatePresence(params long[] UserIds)
        {
            var statuses = await GetPresence(AccountManager.LastValidAccount, UserIds);
            if (statuses == null || AccountManager.Instance == null) return;

            AccountManager.Instance.InvokeIfRequired(() =>
            {
                var updated = new List<Account>();
                foreach (var account in AccountManager.AccountsList)
                {
                    if (!statuses.TryGetValue(account.UserID, out var status)) continue;
                    account.Presence = status;
                    updated.Add(account);
                }
                if (updated.Count > 0) AccountManager.Instance.AccountsView.RefreshObjects(updated);
            });
        }

        public static Task<Dictionary<long, UserPresence>> GetPresence(params long[] UserIds) =>
            GetPresence(AccountManager.LastValidAccount, UserIds);

        private static async Task<Dictionary<long, UserPresence>> GetPresence(Account viewer, long[] userIds)
        {
            if (userIds.Length == 0) return new Dictionary<long, UserPresence>();

            const string path = "v1/presence/users";
            var request = viewer?.MakeRequest(path, Method.Post) ?? new RestRequest(path, Method.Post);
            request.Timeout = 10000;
            request.AddStringBody(JsonConvert.SerializeObject(new { userIds }), DataFormat.Json);
            try
            {
                var response = await PresenceClient.ExecuteAsync(request);
                if (!response.IsSuccessful || string.IsNullOrWhiteSpace(response.Content)) return null;

                var entries = JObject.Parse(response.Content)["userPresences"] as JArray;
                if (entries == null) return null;

                var statuses = new Dictionary<long, UserPresence>();
                foreach (var entry in entries)
                {
                    var status = entry.ToObject<UserPresence>();
                    if (status != null && status.userId > 0) statuses[status.userId] = status;
                }
                return statuses;
            }
            catch (Exception ex) when (ex is JsonException || ex is System.Net.Http.HttpRequestException || ex is OperationCanceledException)
            {
                return null;
            }
        }

        public static async Task<UserPresence> GetPresenceSingular(long UserId, Account viewer = null)
        {
            var statuses = await GetPresence(viewer ?? AccountManager.LastValidAccount, new[] { UserId });
            return statuses != null && statuses.TryGetValue(UserId, out var status) ? status : null;
        }
    }

    public class UserPresence
    {
        public UserPresenceType userPresenceType { get; set; }
        public string lastLocation { get; set; }
        public long? placeId { get; set; }
        public long? rootPlaceId { get; set; }
        public string? gameId { get; set; }
        public long? universeId { get; set; }
        public long userId { get; set; }
        public DateTime lastOnline { get; set; }
    }

    public enum UserPresenceType
    {
        Offline,
        Online,
        InGame,
        InStudio
    }
}
