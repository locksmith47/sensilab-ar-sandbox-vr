//  
//  GeologyFileManager.cs
//
//	Copyright 2021 SensiLab, Monash University <sensilab@monash.edu>
//
//  This file is part of sensilab-ar-sandbox.
//
//  sensilab-ar-sandbox is free software: you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation, either version 3 of the License, or
//  (at your option) any later version.
// 
//  sensilab-ar-sandbox is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//  GNU General Public License for more details.
// 
//  You should have received a copy of the GNU General Public License
//  along with sensilab-ar-sandbox.  If not, see <https://www.gnu.org/licenses/>.
//

using System;
using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Collections.Generic;
using UnityEngine;

namespace ARSandbox.GeologySimulation
{
    // Saves geology setups as JSON files in Application.persistentDataPath/GeologySimulation.
    //
    // The original sandbox used BinaryFormatter plus a separate filename list file. That is
    // unreliable on the Quest's IL2CPP build (reflection-based, and stripping can remove the
    // parts it needs), so saves now use JsonUtility and the list is read from the folder.
    // Older binary .geo files are still read, so saves made on the PC keep loading.
    public class GeologyFileManager
    {
        private const string SAVE_DIRECTORY_FOLDER = "GeologySimulation";
        private const string GEOLOGY_FILE_SUFFIX = ".geo";

        private static bool geologyFilesLoaded = false;
        private static List<SerialisedGeologyFile> loadedGeologyFiles = new List<SerialisedGeologyFile>();

        public static List<SerialisedGeologyFile> GetLoadedGeologyFiles()
        {
            if (!geologyFilesLoaded)
            {
                LoadGeologyFiles();
                geologyFilesLoaded = true;
            }

            SortLoadedGeologyFiles();
            return loadedGeologyFiles;
        }
        private static string GetGeologyDirectory()
        {
            string geologyDirectory = Path.Combine(Application.persistentDataPath, SAVE_DIRECTORY_FOLDER);
            if (!Directory.Exists(geologyDirectory))
            {
                Directory.CreateDirectory(geologyDirectory);
            }
            return geologyDirectory;
        }
        private static string GetFilePath(string filename)
        {
            return Path.Combine(GetGeologyDirectory(), SafeFileName(filename) + GEOLOGY_FILE_SUFFIX);
        }
        // Keep the display name as typed, but never let it break the path.
        private static string SafeFileName(string filename)
        {
            if (string.IsNullOrEmpty(filename)) return "Untitled";

            StringBuilder sb = new StringBuilder(filename.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in filename)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            string safe = sb.ToString().Trim().TrimEnd('.');
            return safe.Length > 0 ? safe : "Untitled";
        }
        private static bool NameInUse(string filename)
        {
            foreach (SerialisedGeologyFile file in loadedGeologyFiles)
            {
                if (string.Equals(SafeFileName(file.Filename), SafeFileName(filename), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return File.Exists(GetFilePath(filename));
        }
        // "Name" if free, otherwise "Name 2", "Name 3", ...
        public static string GetUniqueName(string filename)
        {
            if (!geologyFilesLoaded) GetLoadedGeologyFiles();

            filename = string.IsNullOrEmpty(filename) ? "Untitled" : filename.Trim();
            if (!NameInUse(filename)) return filename;

            for (int i = 2; i < 1000; i++)
            {
                string candidate = filename + " " + i;
                if (!NameInUse(candidate)) return candidate;
            }
            return filename + " " + DateTime.Now.ToString("yyyyMMddHHmmss");
        }
        private static void LoadGeologyFiles()
        {
            loadedGeologyFiles = new List<SerialisedGeologyFile>();

            string[] filePaths;
            try
            {
                filePaths = Directory.GetFiles(GetGeologyDirectory(), "*" + GEOLOGY_FILE_SUFFIX);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GeologyFileManager] Could not list saved geology files: " + e);
                return;
            }

            foreach (string filePath in filePaths)
            {
                SerialisedGeologyFile geologyFile = ReadGeologyFile(filePath);
                if (geologyFile == null) continue;

                if (string.IsNullOrEmpty(geologyFile.Filename))
                {
                    geologyFile.Filename = Path.GetFileNameWithoutExtension(filePath);
                }
                loadedGeologyFiles.Add(geologyFile);
            }
            Debug.Log("[GeologyFileManager] Loaded " + loadedGeologyFiles.Count + " geology file(s) from " + GetGeologyDirectory());
        }
        private static SerialisedGeologyFile ReadGeologyFile(string filePath)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                if (LooksLikeJson(bytes))
                {
                    string json = Encoding.UTF8.GetString(bytes);
                    return JsonUtility.FromJson<SerialisedGeologyFile>(json);
                }
                return ReadLegacyBinaryFile(bytes);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[GeologyFileManager] Could not read " + filePath + ": " + e.Message);
                return null;
            }
        }
        private static bool LooksLikeJson(byte[] bytes)
        {
            foreach (byte b in bytes)
            {
                // Skip a UTF-8 byte order mark and whitespace.
                if (b == 0xEF || b == 0xBB || b == 0xBF || b == ' ' || b == '\t' || b == '\r' || b == '\n') continue;
                return b == '{';
            }
            return false;
        }
        // Files saved by the original desktop sandbox.
        private static SerialisedGeologyFile ReadLegacyBinaryFile(byte[] bytes)
        {
#pragma warning disable SYSLIB0011
            BinaryFormatter bf = new BinaryFormatter();
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                return (SerialisedGeologyFile)bf.Deserialize(ms);
            }
#pragma warning restore SYSLIB0011
        }
        private static bool WriteGeologyFile(SerialisedGeologyFile geologyFile)
        {
            string filePath = GetFilePath(geologyFile.Filename);
            string tempPath = filePath + ".tmp";
            try
            {
                string json = JsonUtility.ToJson(geologyFile, true);
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                if (File.Exists(filePath)) File.Delete(filePath);
                File.Move(tempPath, filePath);
                Debug.Log("[GeologyFileManager] Saved geology file " + filePath);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[GeologyFileManager] Could not save " + filePath + ": " + e);
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (Exception) { }
                return false;
            }
        }
        public static bool SaveGeologyFile(SerialisedGeologyFile geologyFile)
        {
            if (!geologyFilesLoaded)
            {
                GetLoadedGeologyFiles();
            }
            if (NameInUse(geologyFile.Filename))
            {
                Debug.LogWarning("[GeologyFileManager] A geology file called " + geologyFile.Filename + " already exists.");
                return false;
            }
            if (!WriteGeologyFile(geologyFile)) return false;

            loadedGeologyFiles.Add(geologyFile);
            return true;
        }
        public static bool RenameGeologyFile(string newName, SerialisedGeologyFile geologyFile)
        {
            if (!geologyFilesLoaded) GetLoadedGeologyFiles();

            bool sameFile = string.Equals(SafeFileName(newName), SafeFileName(geologyFile.Filename), StringComparison.OrdinalIgnoreCase);
            if (!sameFile && NameInUse(newName))
            {
                // Cannot rename to a file that already exists.
                return false;
            }

            string oldName = geologyFile.Filename;
            string oldPath = GetFilePath(oldName);

            geologyFile.Filename = newName;
            if (!WriteGeologyFile(geologyFile))
            {
                geologyFile.Filename = oldName;
                return false;
            }
            if (!sameFile)
            {
                try { if (File.Exists(oldPath)) File.Delete(oldPath); }
                catch (Exception e) { Debug.LogWarning("[GeologyFileManager] Could not remove " + oldPath + ": " + e.Message); }
            }
            if (!loadedGeologyFiles.Contains(geologyFile)) loadedGeologyFiles.Add(geologyFile);
            return true;
        }
        public static bool DeleteGeologyFile(SerialisedGeologyFile geologyFile)
        {
            string filePath = GetFilePath(geologyFile.Filename);

            try
            {
                if (File.Exists(filePath)) File.Delete(filePath);
                loadedGeologyFiles.Remove(geologyFile);
            }
            catch (Exception e)
            {
                Debug.LogError("[GeologyFileManager] Could not delete " + filePath + ": " + e);
                return false;
            }

            return true;
        }
        private static void SortLoadedGeologyFiles()
        {
            loadedGeologyFiles.Sort(delegate (SerialisedGeologyFile x, SerialisedGeologyFile y)
            {
                return string.Compare(x.Filename, y.Filename, StringComparison.OrdinalIgnoreCase);
            });
        }
    }
}
