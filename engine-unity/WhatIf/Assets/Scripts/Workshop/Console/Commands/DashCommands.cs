namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Registers and handles <c>//dash</c> (WI-066): opens the fullscreen in-game <see cref="ZonioDashboardScreen"/>
    /// instead of launching an external browser.
    /// </summary>
    public static class DashCommands
    {
        public static void Register(ConsoleRegistry r)
        {
            r.Register(new ConsoleCommand
            {
                Name = "dash",
                MaxArgs = 0,
                Summary = "otevře celoobrazovkový dashboard Zonio ve hře (Esc zavře)",
                Detail = "Zobrazí přehled jednotek, živé hodnoty, kvalitu telemetrie a stav upstreamu přímo ve hře (bez prohlížeče). Esc zavře dashboard i konzoli.",
                Handler = OpenDash
            });
        }

        static void OpenDash(ConsoleCall c)
        {
            if (c.Boot == null || c.View == null)
            {
                c.Err("klient není připraven");
                return;
            }
            var screen = c.Boot.GetComponent<ZonioDashboardScreen>();
            if (screen == null) screen = c.Boot.gameObject.AddComponent<ZonioDashboardScreen>();
            screen.Open(c.View);
            c.Ok("dashboard otevřen (Esc = zavřít)");
        }
    }
}
