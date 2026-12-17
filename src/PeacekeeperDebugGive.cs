using EFT;
using EFT.Communications;
using SPT.Reflection.Utils;

namespace Peacekeeper
{
    /// <summary>
    /// The F12 debug give: asks the server mod (PeacekeeperDebugGive item event) for a loaded Peacekeeper with three spare
    /// clips, one clip, or one of every attachment, straight into the stash. Hideout only: in a raid the stash isn't the live inventory.
    /// </summary>
    internal static class PeacekeeperDebugGive
    {
        private const string Action = "PeacekeeperDebugGive";

        public static void Send(string what)
        {
            if (!(LocalPlayer.Get() is HideoutPlayer))
            {
                Notify("Peacekeeper: use the debug give in the hideout.");
                return;
            }
            ClientBackendSession session = ClientAppUtils.GetMainApp()?.GetClientBackEndSession() as ClientBackendSession;
            if (session == null)
            {
                PeacekeeperPlugin.Log.LogWarning("Debug give: no backend session");
                return;
            }
            session.SendOperationRightNow(new GiveOperation { Action = Action, item = what }, result =>
            {
                if (result == null || result.Failed)
                {
                    PeacekeeperPlugin.Log.LogWarning($"Debug give {what} refused: {result?.Error}");
                    Notify($"Peacekeeper: {result?.Error}");
                }
                else
                {
                    PeacekeeperPlugin.Log.LogInfo($"Debug give {what}: done");
                    Notify(what == "weapon" ? "Peacekeeper and 3 magazines put in your stash."
                        : what == "parts" ? "Every Peacekeeper attachment put in your stash."
                        : "Peacekeeper magazine put in your stash.");
                }
            });
        }

        private static void Notify(string text)
        {
            try
            {
                NotificationManager.DisplayMessageNotification(text);
            }
            catch
            {
            }
        }

        /// <summary>Item event body; field names match the server's PeacekeeperGiveRequest.</summary>
        private class GiveOperation
        {
            public string Action;
            public string item;
        }
    }
}
