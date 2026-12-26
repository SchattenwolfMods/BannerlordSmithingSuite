using System;
using SmithingSuite.Config;
using SmithingSuite.Logic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using Path = System.IO.Path;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// The game side of the settings file: finds the Configs folder, loads once at module load (before MCM saves and
    /// drops the old values), writes the files once texts are loaded, and tells the player about a broken file.
    /// </summary>
    public static class UserSettings
    {
        private static UserConfigFile _file;
        private static bool _written;
        private static SmeltValueStep _smeltValueStep;
        private static SettingsReport _report;
        private static string _loadFailedNotice;

        public static bool IsLoaded => _file != null;

        public static void Load()
        {
            try
            {
                string configs = Path.GetDirectoryName(new PlatformFilePath(EngineFilePaths.ConfigsPath, "x").FileFullPath);
                _file = UserConfigFile.Load(configs, SmithingSuiteUserSettings.ModuleId,
                    SmithingSuiteUserSettings.Keys(Text), SmithingSuiteUserSettings.OldMcmPath(configs));
                _report = SmithingSuiteUserSettings.Apply(_file);
                LogLoader(_report.LogLines);

                // After the takeover has backed up the MCM file, before MCM reads it.
                _smeltValueStep = SmeltValueOnce.Run(configs, line => SmithingLog.Always("SETTINGS " + line));
            }
            catch (Exception ex)
            {
                _loadFailedNotice = SmithingSuiteUserSettings.LoadFailed();
                SmithingLog.Error("UserSettings: could not load the settings file - " + ex);
            }
        }

        /// <summary>Main menu: the texts are loaded, so the files can be written with comments.</summary>
        public static void OnMainMenu()
        {
            if (_written)
            {
                return;
            }

            _written = true;
            // In case MCM had read its file before the one-time step changed it: its next save must not bring the 0 back.
            SmithingSuiteMcmSettings mcm = SmithingSuiteMcmSettings.Instance;
            if (_smeltValueStep == SmeltValueStep.Raised && mcm != null && mcm.MaxSmeltValue == 0)
            {
                mcm.MaxSmeltValue = SmeltGuardRules.DefaultMaxSmeltValue;
            }

            try
            {
                _file?.Write(Text("{=SmithingSuite_Cfg_Header}Smithing Suite - fine tuning. Changes apply after a restart of the game."));
                ShowProblems();
            }
            catch (Exception ex)
            {
                SmithingLog.Error("UserSettings: could not write the settings file - " + ex);
            }
        }

        /// <summary>
        /// A chat line while the settings file is broken, one that names the rejected values, and one for each old
        /// value that was not taken over.
        /// </summary>
        public static void ShowProblems()
        {
            if (_loadFailedNotice != null)
            {
                Chat(Text(_loadFailedNotice));
            }

            if (_file == null)
            {
                return;
            }

            if (_file.BrokenFile != null)
            {
                Chat(Text(SettingsReport.BrokenNotice) + _file.BrokenFile);
            }

            if (_report?.InvalidNotice != null)
            {
                Chat(Text(_report.InvalidNotice) + string.Join(", ", _report.InvalidValues));
            }

            foreach (string missed in _file.MissedOldValues)
            {
                Chat(Text("{=SmithingSuite_Cfg_Missed}Smithing Suite: an old menu value was not taken over: ") + missed);
            }

            string smeltValueNotice = SmeltValueOnce.Notice(_smeltValueStep);
            if (smeltValueNotice != null)
            {
                Chat(Text(smeltValueNotice));
            }

            LogLoader(_file.DrainLog());
        }

        private static void LogLoader(System.Collections.Generic.IEnumerable<string> lines)
        {
            foreach (string line in lines)
            {
                SmithingLog.Always("SETTINGS " + line);
            }
        }

        /// <summary>Stores a value the player set in the game (slider, wait menu); false when it could not be saved.</summary>
        public static bool SetInGame(string name, object value)
        {
            try
            {
                return _file != null && SmithingSuiteUserSettings.SetInGame(
                    _file, name, value, line => SmithingLog.Always("SETTINGS " + line));
            }
            catch (Exception ex)
            {
                SmithingLog.Error("UserSettings: could not save " + name + " - " + ex);
                return false;
            }
        }

        private static string Text(string marked) => new TextObject(marked).ToString();

        private static void Chat(string message) =>
            InformationManager.DisplayMessage(new InformationMessage(message, Colors.Red));
    }
}
