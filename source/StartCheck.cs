using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Sovereign
{
    // Self-test: the program itself, started the way you do it. 1.7.0 passed every other check and then crashed right here.
    static partial class SelfCheck
    {
        static void StartTest()
        {
            var ways = new[]
            {
                new[] { "opened by you", "", "ask", "True", "sovereign" },
                new[] { "opened by you, Enhancements first", "", "enhancements", "True", "enhancements" },
                new[] { "after an update", "--updated-open", "sovereign", "True", "sovereign" },
                new[] { "with Windows, then a click on its icon", "--tray", "ask", "True", "sovereign" },
                new[] { "the very first time", "", "ask", "False", "still in the startup window" },
            };
            var all = ways.Select((w, i) =>
            {
                string d = Path.Combine(dir, "start" + i), r = Path.Combine(d, "roaming");
                if (Directory.Exists(d)) Directory.Delete(d, true);
                Directory.CreateDirectory(r);
                string clips = Path.Combine(d, "clips");
                if (w[3] == "True") File.WriteAllLines(Path.Combine(r, "settings.ini"), new[] { "ClipsFolder=" + clips, "ReplayEnabled=False", "MicAudio=False", "WelcomeVoice=False", "Sounds=False", "AutoUpdate=False", "ProfileName=Test", "SignedIn=True", "RememberMe=True", "StartMinimized=True", "OpenFirst=" + w[2] });
                else File.WriteAllLines(Path.Combine(r, "settings.ini"), new[] { "ClipsFolder=" + clips, "ReplayEnabled=False", "MicAudio=False", "WelcomeVoice=False", "Sounds=False", "AutoUpdate=False" });
                if (i == 0)     // and with a config set as Auto Load
                {
                    File.AppendAllText(Path.Combine(r, "settings.ini"), "AutoConfig=Ranked\r\nFps=75\r\n");
                    Directory.CreateDirectory(Path.Combine(r, "configs"));
                    File.WriteAllText(Path.Combine(r, "configs", "Ranked.sovereignconfig"), "# Sovereign config\n# Name: Ranked\nFps=90\n");
                }
                var p = Process.Start(new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, "--start-test \"" + d + "\" " + w[1]) { UseShellExecute = false });
                return Tuple.Create(w, d, p);
            }).ToList();
            foreach (var a in all)
            {
                bool ended = a.Item3.WaitForExit(40000);
                if (!ended) try { a.Item3.Kill(); } catch { }
                string l = Path.Combine(a.Item2, "local"), result = Path.Combine(l, "result.txt"), log = Path.Combine(l, "Sovereign.log");
                string said = File.Exists(result) ? File.ReadAllText(result) : "it never got there";
                var wrong = File.Exists(log) ? File.ReadAllLines(log).Where(x => x.Contains("Fatal") || x.Contains("UI error")).ToList() : new List<string> { "no log" };
                Check(ended && a.Item3.ExitCode == 0 && said.StartsWith(a.Item1[4]) && wrong.Count == 0, a.Item1[0] + ": " + said + " ms" + string.Concat(wrong.Select(x => "; " + x)));
            }
            string set = File.ReadAllText(Path.Combine(dir, "start0", "roaming", "settings.ini")), back = Path.Combine(dir, "start0", "roaming", "configs", Configs.BackupName + Configs.Ext);
            Check(set.Contains("Fps=90") && File.Exists(back) && File.ReadAllText(back).Contains("Fps=75"), "a config set as Auto Load was on from the start, and what was there before is kept");
        }
    }
}
