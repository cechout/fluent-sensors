using Microsoft.Win32;
using System;
using System.Collections.Generic;


namespace FluentSensors.Features.CsvLogging
{
    // the windows game list:
    // the executables Windows has recognized as games (Game Bar, game mode), by full path, from
    // HKCU\System\GameConfigStore\Children\<id>\MatchedExeFullPath
    //
    // read from the current user; an elevated app running under a different admin account reads that accounts list
    public static class WinGameList
    {
        private const string ChildrenKeyPath = @"System\GameConfigStore\Children";

        // a fresh snapshot; empty when the key is missing (game bar data never written) or unreadable
        public static HashSet<string> Read()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using var children = Registry.CurrentUser.OpenSubKey(ChildrenKeyPath);
                if (children == null) return paths;

                foreach (string name in children.GetSubKeyNames())
                {
                    using var child = children.OpenSubKey(name);
                    if (child?.GetValue("MatchedExeFullPath") is string path && path.Length > 0)
                    {
                        paths.Add(path);
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                // no list, the tearing flag still sorts
            }

            return paths;
        }
    }
}
