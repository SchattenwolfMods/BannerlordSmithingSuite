using System;
using SmithingSuite.Config;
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

        public static bool IsLoaded => _file != null;

        public static void Load()
        {
            try
            {
                string configs = Path.GetDirectoryName(new PlatformFilePath(EngineFilePaths.ConfigsPath, "x").FileFullPath);
                _file = UserConfigFile.Load(configs, SmithingSuiteUserSettings.ModuleId,
                    SmithingSuiteUserSettings.Keys(Text), SmithingSuiteUserSettings.OldMcmPath(configs));
                SmithingSuiteUserSettings.Apply(_file);
            }
            catch (Exception ex)
            {
                // Unknown values: the defaults may be looser than the player's, so nothing is smelted automatically.
                SmithingSuiteConfig.SmeltingPaused = true;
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

        /// <summary>A chat line while the settings file is broken, and one for each old value that was not taken over.</summary>
        public static void ShowProblems()
        {
            if (_file == null)
            {
                return;
            }

            if (_file.BrokenFile != null)
            {
                Chat(Text("{=SmithingSuite_Cfg_Broken}Smithing Suite: the settings file cannot be read. Defaults apply and nothing is smelted automatically: ") + _file.BrokenFile);
            }

            foreach (string missed in _file.MissedOldValues)
            {
                Chat(Text("{=SmithingSuite_Cfg_Missed}Smithing Suite: an old menu value was not taken over: ") + missed);
            }

            foreach (string line in _file.DrainLog())
            {
                SmithingLog.Always("SETTINGS " + line);
            }
        }

        /// <summary>Stores a value the player set in the game (slider, wait menu); false when it could not be saved.</summary>
        public static bool SetInGame(string name, object value)
        {
            try
            {
                return _file != null && _file.SetInGame(name, value);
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
