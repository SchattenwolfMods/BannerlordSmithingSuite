using TaleWorlds.CampaignSystem;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// Writes the proof log's DAY line at every daily tick (only when something happened that day -
    /// <see cref="ProofLog.WriteDay"/> decides). A behavior of its own because the line covers both the
    /// smithing runs and the travel recovery.
    /// </summary>
    public class ProofDayBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        }

        public override void SyncData(IDataStore dataStore)
        {
        }

        private void OnDailyTick()
        {
            // The proof switch may have been changed in MCM since the last run; bridge it so the line follows it.
            SmithingSuiteMcmSettings.Apply();
            ProofLog.WriteDay();
        }
    }
}
