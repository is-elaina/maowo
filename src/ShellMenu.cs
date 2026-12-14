using Microsoft.Win32;

namespace CatNest
{
    public static class ShellMenu
    {
        private const string Verb = "CatNest.7Zip";
        private const string Title = "猫窝 7-Zip";

        public static void Register(string sevenFm)
        {
            RegisterAt(@"Software\Classes", sevenFm);
        }

        public static void Unregister()
        {
            UnregisterAt(@"Software\Classes");
        }

        public static void RegisterAt(string classesRoot, string sevenFm)
        {
            SetVerb(classesRoot + @"\*\shell\" + Verb, sevenFm, "\"%1\"");
            SetVerb(classesRoot + @"\Directory\shell\" + Verb, sevenFm, "\"%1\"");
            SetVerb(classesRoot + @"\Directory\Background\shell\" + Verb, sevenFm, "\"%V\"");
        }

        public static void UnregisterAt(string classesRoot)
        {
            TryDelete(classesRoot + @"\*\shell\" + Verb);
            TryDelete(classesRoot + @"\Directory\shell\" + Verb);
            TryDelete(classesRoot + @"\Directory\Background\shell\" + Verb);
        }

        private static void SetVerb(string keyPath, string sevenFm, string argument)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                key.SetValue("", Title);
                key.SetValue("Icon", "\"" + sevenFm + "\",0");
                using (RegistryKey command = key.CreateSubKey("command"))
                    command.SetValue("", "\"" + sevenFm + "\" " + argument);
            }
        }

        private static void TryDelete(string keyPath)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(keyPath, false); } catch { }
        }
    }
}
