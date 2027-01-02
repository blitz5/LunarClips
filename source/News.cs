using System.Linq;

namespace Sovereign
{
    /// <summary>What changed in the last versions, for Settings, About. Add the new one on top with each release: the
    /// self-test fails if the newest one here isn't the version it's built as.</summary>
    static class News
    {
        public class Version
        {
            public string Number, Date;
            public string[][] Lines;    // "Added", "Fixed" or "Removed", and what
        }

        static Version V(string number, string date, params string[] lines)
        {
            return new Version { Number = number, Date = date, Lines = lines.Select(l => l.Split(new[] { ' ' }, 2)).ToArray() };
        }

        public static readonly Version[] All =
        {
            V("1.8.0", "Jan 1, 2027",
                "Added Motion blur on the clips you save, at their full frame rate. It's in Clipping, Settings",
                "Added It follows how things move, so the picture smears like a real camera's and your crosshair stays sharp",
                "Fixed Blur in the player no longer brings a clip down to 60 fps",
                "Added Configs made simple: save, load, and a Config ID to send your setup to a friend",
                "Added Auto Load: a config that's loaded every time Sovereign starts",
                "Removed Config files: the Config ID does that now"),
            V("1.7.1", "Jan 1, 2027",
                "Fixed Sovereign 1.7.0 closed right after you opened it",
                "Added Eleven languages, a menu scale, a windows scale and a colour for the app's look",
                "Added A small retro loader with all of that behind its gear. It can open one of the two apps by itself",
                "Added Enhancements: the new name for Tweaks, with a button to go there and back",
                "Fixed Your voice in clips when the mic you picked isn't plugged in: another one is used until it's back",
                "Removed The Genius button under the lyrics"),
            V("1.7.0", "Jan 1, 2027",
                "Added Mic sets are the Microphone tab now, with everything built in: no Equalizer APO to install",
                "Added A full editor for them: knobs, tabs, a graph and plugin panels",
                "Added Bring your Equalizer APO over, with its sets and plugins",
                "Added A new menu by the clock, with a switch for instant replay",
                "Added Macros that type text, click a spot or drag",
                "Added No delay for macros",
                "Fixed The welcome voice says \"Welcome to Sovereign\" again",
                "Removed Lots of text that explained itself. Point at a setting's name for more",
                "Removed The Website button in the loader"),
            V("1.6.0", "Jan 1, 2027",
                "Added A second app, Tweaks: mouse, keyboard, macros and mic sets",
                "Added Pick which app to open in the loader",
                "Added A 3D mouse and keyboard: click a part or a key to set it",
                "Added Optimize: the tweaks for less delay in one click, and one to put it all back",
                "Added Faster key repeat than Windows has, and any key off in games",
                "Removed Macros and mic sets from Sovereign: they're in Tweaks now"),
            V("1.5.7", "Jan 1, 2027",
                "Added Mic sets: pick how you sound in every app (with Equalizer APO)"),
            V("1.5.6", "Dec 31, 2026",
                "Added Frame rates up to 360",
                "Fixed Your frame rate isn't held to your screen's any more",
                "Fixed The Macros page starts with your macros, without the big warning"),
            V("1.5.5", "Dec 31, 2026",
                "Added A plain performance overlay: white text, no box",
                "Fixed Clipping is at the top of the menu"),
            V("1.5.4", "Dec 31, 2026",
                "Added A new loader with your profile and what's new",
                "Added A banner for your profile",
                "Added Quick settings in the loader",
                "Added Long song names slide so you can read them",
                "Added Drag the player's time bar to jump in the song",
                "Added Lyrics are found by themselves",
                "Fixed Sovereign opens in about a second"),
            V("1.5.3", "Dec 31, 2026",
                "Added Lyrics from three free sites, one after another",
                "Added A button that looks for lyrics on Genius",
                "Fixed The buttons on the music player work",
                "Fixed Lyrics for songs from SoundCloud and YouTube",
                "Removed Keyboard looks with a mouse or for games"),
            V("1.5.2", "Dec 31, 2026",
                "Added New music player, visualizer and lyrics panels",
                "Fixed Picking a look replaces the one you had",
                "Removed Arrows for the scroll wheel"),
            V("1.5.1", "Dec 31, 2026",
                "Added One row of colours for all your overlays",
                "Fixed The Library opens fast with hundreds of clips",
                "Removed The Crosshairs and Colours tabs"),
            V("1.5.0", "Dec 31, 2026",
                "Added The new name, crown and glass look",
                "Added Capture, Library and Settings in one place"),
            V("1.4.9", "Dec 30, 2026",
                "Added Ready-made keyboard and mouse overlays",
                "Added Your own pictures of mice"),
            V("1.4.8", "Dec 30, 2026",
                "Fixed Replay stopping when Windows refused a sound"),
            V("1.4.7", "Dec 29, 2026",
                "Added A clip editor: cut, crop and set the volume",
                "Fixed Smoother clips, right up to your key press"),
        };
    }
}
