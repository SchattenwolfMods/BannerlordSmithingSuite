using System;
using System.IO;
using Newtonsoft.Json.Linq;
using SmithingSuite.Logic;

namespace SmithingSuite.Config
{
    /// <summary>What <see cref="SmeltValueOnce.Run"/> did.</summary>
    public enum SmeltValueStep
    {
        /// <summary>Done before, or no stored 0.</summary>
        Nothing,

        /// <summary>The stored 0 is now the default limit; tell the player.</summary>
        Raised,

        /// <summary>The value may still be an unchecked 0: smelting is paused for this session; tell the player.</summary>
        Failed
    }

    /// <summary>
    /// 1.0.0 stored a Max Smelt Value of 0 by default. It meant little then, as quality and own work were protected;
    /// now it means no protection by value at all, so a stored 0 becomes the default limit exactly once. A marker file,
    /// written at the first start whether or not anything changes, keeps a 0 the player sets later. Engine-free; run it
    /// at module load, before MCM reads its file and after the settings takeover has backed that file up.
    /// </summary>
    public static class SmeltValueOnce
    {
        private const string Key = "MaxSmeltValue";

        public static string MarkerPath(string configsDirectory) =>
            Path.Combine(configsDirectory, "SchattenwolfMods", SmithingSuiteUserSettings.ModuleId + ".smeltvalue-checked");

        /// <summary>
        /// The marker is written before the value, so the step cannot run twice. Where it cannot be completed, no value
        /// is changed and <see cref="SmithingSuiteConfig.SmeltingPaused"/> is set: a deliberate 0 is never overridden
        /// silently, and nothing is smelted that was not before. It is tried again at the next start.
        /// </summary>
        public static SmeltValueStep Run(string configsDirectory, Action<string> log)
        {
            string marker = MarkerPath(configsDirectory);
            if (File.Exists(marker))
                return SmeltValueStep.Nothing;

            string mcm = SmithingSuiteUserSettings.OldMcmPath(configsDirectory);
            JObject stored = null;
            try
            {
                if (File.Exists(mcm))
                    stored = JObject.Parse(File.ReadAllText(mcm));
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                // MCM cannot read it either and starts from the default limit.
                log("max smelt value: " + mcm + " is broken, nothing to change: " + ex.Message);
            }
            catch (Exception ex)
            {
                return Fail(log, "cannot read " + mcm + ": " + ex.Message);
            }

            JToken value = stored?[Key];
            bool zero = value != null && (value.Type == JTokenType.Integer || value.Type == JTokenType.Float) && (double)value == 0;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(marker));
                File.WriteAllText(marker, "Smithing Suite has checked Max Smelt Value once. Keep this file: without it a value of 0 is raised again.\r\n");
            }
            catch (Exception ex)
            {
                if (zero)
                    return Fail(log, "cannot write " + marker + ": " + ex.Message);
                log("max smelt value: cannot write " + marker + ": " + ex.Message);
                return SmeltValueStep.Nothing;
            }

            if (!zero)
                return SmeltValueStep.Nothing;

            try
            {
                stored[Key] = SmeltGuardRules.DefaultMaxSmeltValue;
                string temp = mcm + ".tmp";
                File.WriteAllText(temp, stored.ToString());
                File.Replace(temp, mcm, null);
            }
            catch (Exception ex)
            {
                // Without the marker the step runs again; with it the 0 would stay unnoticed.
                TryDelete(marker, log);
                return Fail(log, "cannot write " + mcm + ": " + ex.Message);
            }

            log("max smelt value: the stored 0 is now " + SmeltGuardRules.DefaultMaxSmeltValue + " in " + mcm);
            return SmeltValueStep.Raised;
        }

        /// <summary>The chat line for <paramref name="step"/> as "{=id}English", or null when there is nothing to say.</summary>
        public static string Notice(SmeltValueStep step)
        {
            switch (step)
            {
                case SmeltValueStep.Raised:
                    return "{=SmithingSuite_Cfg_SmeltValueRaised}Smithing Suite: Max Smelt Value was 0, the old default, and is now 10000, so weapons worth more are not smelted. For no limit set it to 0 again in the mod options.";
                case SmeltValueStep.Failed:
                    return "{=SmithingSuite_Cfg_SmeltValueFailed}Smithing Suite: the one-time check of Max Smelt Value failed, a settings file cannot be read or written. Nothing is smelted automatically until the next successful start.";
                default:
                    return null;
            }
        }

        private static SmeltValueStep Fail(Action<string> log, string reason)
        {
            SmithingSuiteConfig.SmeltingPaused = true;
            log("max smelt value: " + reason + " - nothing is smelted automatically this session");
            return SmeltValueStep.Failed;
        }

        private static void TryDelete(string path, Action<string> log)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                log("max smelt value: cannot delete " + path + ": " + ex.Message);
            }
        }
    }
}
