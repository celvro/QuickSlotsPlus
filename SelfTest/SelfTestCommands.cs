#if SELFTEST
using Nautilus.Commands;
using Nautilus.Handlers;
using UnityEngine;

namespace QuickSlotsPlus.SelfTest
{
    /*
     * Console commands for the in-game self-test. Only compiled into builds made with /p:SelfTest=true;
     * see TESTING.md. Open the dev console (Shift+Enter, or F3 then the console toggle) in a loaded save.
     */
    public static class SelfTestCommands
    {
        public static void Register()
        {
            ConsoleCommandsHandler.RegisterConsoleCommands(typeof(SelfTestCommands));
            QuickSlotsPlus.logger.LogInfo("SELF-TEST BUILD: type qsp_selftest in the dev console. Do not ship this DLL.");
        }

        [ConsoleCommand("qsp_selftest")]
        public static string RunSelfTest()
        {
            if (SelfTestRunner.Running)
            {
                return "QuickSlots+ self-test is already running.";
            }

            var host = new GameObject("QuickSlotsPlus SelfTest");
            Object.DontDestroyOnLoad(host);
            host.AddComponent<SelfTestRunner>();
            return "QuickSlots+ self-test started. Don't touch the keyboard until it reports back (about 10 seconds).";
        }
    }
}
#endif
