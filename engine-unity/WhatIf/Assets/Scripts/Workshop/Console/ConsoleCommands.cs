using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>What a handler gets: its arguments, the services, and the ways to answer (chat line, popup, coroutine).</summary>
    public sealed class ConsoleCall
    {
        public ConsoleView View;
        public ConsoleCommand Command;
        public string[] Args = new string[0];

        public WorkshopBootstrap Boot { get { return View.Boot; } }
        public ZonioWorkshopClient Zonio { get { return View.Boot.Zonio; } }
        public ConsoleActions Actions { get { return View.Actions; } }
        public ConsoleRegistry Registry { get { return View.Registry; } }

        public void Ok(string text) { View.Say(ChatKind.Ok, "OK " + text); }
        public void Err(string text) { View.Say(ChatKind.Err, "ERR " + text); }
        public void Info(string text) { View.Say(ChatKind.Info, text); }
        public void Popup(string title, IList<string> lines) { View.ShowPopup(title, lines); }
        public void Run(IEnumerator coroutine) { View.RunCommandCoroutine(coroutine); }

        /// <summary>Chat line for the outcome of a <see cref="ConsoleActions"/> coroutine: <c>OK ...</c> or <c>ERR &lt;reason&gt;</c>.</summary>
        public void Report(ActionResult r)
        {
            if (r.Ok) { View.Remember(r.UnitId, r.LinkId, r.SlotId); Ok(r.Message); }
            else Err(r.Message);
        }
    }

    /// <summary>
    /// The command set (WI-056). The description of a command is written ONCE, in its <see cref="ConsoleCommand"/> (Usage/Summary/Detail) next to its handler;
    /// <c>//help</c> prints these strings from the registry ("komentáře jako součást kódu"). Handlers hold no logic of their own for the Zonio actions:
    /// they call <see cref="ConsoleActions"/>, the same service layer the removed right-hand panels used.
    /// </summary>
    public static class ConsoleCommands
    {
        public const int LogDefaultLines = 20;       // návrh, nezměřeno
        public const int LogMaxLines = 200;          // návrh, nezměřeno

        public static ConsoleRegistry CreateDefault()
        {
            var r = new ConsoleRegistry();

            // //help [příkaz]: list of all commands, or the detail of one. Reads the registry, so a new command shows up here without touching this handler.
            r.Register(new ConsoleCommand
            {
                Name = "help", Usage = "[příkaz]", MaxArgs = 1,
                Summary = "seznam příkazů, nebo popis jednoho",
                Detail = "Bez argumentu vypíše všechny příkazy. S názvem ukáže jeho použití a popis.",
                Handler = Help
            });

            // //status: reality, spojení upstreamu, canAssemble + důvod odmítnutí, počty jednotek/vazeb, volné sloty. Nahrazuje stavový panel (ZonioHudPanel).
            r.Register(new ConsoleCommand
            {
                Name = "status", MaxArgs = 0,
                Summary = "stav labu: reality, upstream, canAssemble, počty, volné sloty",
                Detail = "Totéž, co dřív ukazoval pravý panel: spojení upstreamu, jestli jde stavět (a proč ne), počet jednotek a vazeb, volné sloty patra. Změny stavu se píšou do chatu samy.",
                Handler = Status
            });

            // //units: tabulka jednotek (id, rodina, slot, stav) + seznam vazeb, v popupu.
            r.Register(new ConsoleCommand
            {
                Name = "units", MaxArgs = 0, NeedsZonio = true,
                Summary = "tabulka jednotek a vazeb (popup)",
                Detail = "Sloupce: id, rodina, slot (f<patro>-s<n>), stav. Pod tabulkou vazby; vazba na odebranou jednotku je označená.",
                Handler = Units
            });

            // //spawn <rodina> [slot]: postaví jednotku. Bez slotu první volný slot aktuálního patra. Stejná služba jako dřívější tlačítko Create.
            r.Register(new ConsoleCommand
            {
                Name = "spawn", Usage = "<rodina> [slot]", MinArgs = 1, MaxArgs = 2, NeedsZonio = true,
                Summary = "postaví jednotku (bez slotu první volný)",
                Detail = "Rodiny: //status nebo chybová hláška vypíše známé. Odmítne: read-only upstream, neznámou rodinu, obsazený slot, žádný volný slot.",
                Handler = c => c.Run(RunSpawn(c))
            });

            // //spawn_id <definitionId>: vyvolá předmět do ruky (held=true) a vrátí spawnId + revizi (WI-086).
            r.Register(new ConsoleCommand
            {
                Name = "spawn_id", Usage = "<definitionId>", MinArgs = 1, MaxArgs = 1, NeedsZonio = true,
                Summary = "vyvolá předmět podle definitionId do ruky (held)",
                Detail = "Založí výskyt v držení bez obsazení slotu a vypíše spawnId i revizi. Pak zaměř slot a vystřel levým tlačítkem.",
                Handler = c => c.Run(RunSpawnHeld(c))
            });

            // //grab <jednotka|spawnId>: vezme existující výskyt do ruky (WI-084/086).
            r.Register(new ConsoleCommand
            {
                Name = "grab", Usage = "<jednotka|spawnId>", MinArgs = 1, MaxArgs = 1, NeedsZonio = true,
                Summary = "vezme existující výskyt do ruky",
                Detail = "Explicitní vyzvednutí existující jednotky (operation=grab) při zachování spawnId.",
                Handler = c => c.Run(RunGrab(c))
            });

            // //release <jednotka|spawnId>: zruší držení a vrátí výskyt na předchozí slot (WI-084/086).
            r.Register(new ConsoleCommand
            {
                Name = "release", Usage = "<jednotka|spawnId>", MinArgs = 1, MaxArgs = 1, NeedsZonio = true,
                Summary = "zruší držení a vrátí výskyt na předchozí slot",
                Detail = "Autoritativní release-hold přes serverovou revizi.",
                Handler = c => c.Run(RunReleaseHold(c))
            });

            // //remove <jednotka>: odebere jednotku i její vazby link_bridge (vazba na odebranou jednotku nezůstane viset - nález WI-055).
            r.Register(new ConsoleCommand
            {
                Name = "remove", Usage = "<jednotka>", MinArgs = 1, MaxArgs = 1, NeedsZonio = true,
                Summary = "odstraní jednotku (a její vazby)",
                Detail = "Jednotka = id z //units, stačí jednoznačný začátek. Nejdřív se odeberou vazby link_bridge této jednotky, potom ona.",
                Handler = c => c.Run(RunRemove(c))
            });

            // //link <zdroj> <cíl>: vazba jednotek (link_bridge; home_binding, když upstream nemá přímý bridge).
            r.Register(new ConsoleCommand
            {
                Name = "link", Usage = "<zdroj> <cíl>", MinArgs = 2, MaxArgs = 2, NeedsZonio = true,
                Summary = "vazba zdroj -> cíl",
                Detail = "Dvě různé jednotky z //units. Id vazby vypíše odpověď; odebere ji //unlink.",
                Handler = c => c.Run(RunLink(c))
            });

            // //unlink <vazba>: odebere vazbu link_bridge (jiný druh upstream odebrat neumí).
            r.Register(new ConsoleCommand
            {
                Name = "unlink", Usage = "<vazba>", MinArgs = 1, MaxArgs = 1, NeedsZonio = true,
                Summary = "odebere vazbu",
                Detail = "Id vazby je v //units pod tabulkou jednotek, stačí jednoznačný začátek.",
                Handler = c => c.Run(RunUnlink(c))
            });

            // //assign <jednotka> <home zařízení>: přiřadí jednotce funkci = home.bind (ZonioControlClient.cs:731-752). Bez HomeBridge: "nepodporováno upstreamem".
            r.Register(new ConsoleCommand
            {
                Name = "assign", Usage = "<jednotka> <home zařízení>", MinArgs = 2, MaxArgs = 2, NeedsZonio = true,
                Summary = "přiřadí jednotce home zařízení (home.bind)",
                Detail = "Funguje jen, když upstream má nastavený HomeBridge (canLinkHome). Jinak odpoví 'nepodporováno upstreamem' a proč.",
                Handler = c => c.Run(RunAssign(c))
            });

            // //values <jednotka>: per-unit telemetrie (kvalita, čas, metriky, aktuátory) + popis jednotky.
            r.Register(new ConsoleCommand
            {
                Name = "values", Usage = "<jednotka>", MinArgs = 1, MaxArgs = 1, NeedsZonio = true,
                Summary = "poslední hodnoty jednotky (popup)",
                Detail = "Vypíše popis jednotky, kvalitu telemetrie (ok/stale/unreadable/fault), čas, metriky a aktuátory. Při jiné kvalitě než ok neukazuje neplatnou hodnotu jako 0.",
                Handler = Values
            });

            // //control <jednotka> <fw příkaz…>: jeden fw.control příkaz jednotce (WI-064 POST /v0/zonio/units/{id}/control); účinek se ukáže v telemetrii (štítek, //values).
            r.Register(new ConsoleCommand
            {
                Name = "control", Usage = "<jednotka> <příkaz…>", MinArgs = 2, NeedsZonio = true,
                Summary = "pošle jednotce fw příkaz (např. bme temp 22.5)",
                Detail = "Příkaz = zbytek řádku, např. //control u_ab12 bme temp 22.5 nebo button press. Odpověď ukáže HTTP stav serveru; změna se pak objeví v telemetrii (štítek jednotky, //values). Odmítne: neznámou jednotku, read-only upstream, příkaz, který server nepřijme.",
                Handler = c => c.Run(RunControl(c))
            });

            // //log [n] [client|server]: posledních n řádků logu (výchozí 20, nejvýš 200) v popupu; bez zdroje klient i server.
            r.Register(new ConsoleCommand
            {
                Name = "log", Usage = "[n] [client|server]", MaxArgs = 2,
                Summary = "posledních n řádků logu klienta a/nebo serveru (popup)",
                Detail = "Klient = <player log>.ui.log (WorkshopUiLog), server = server-requests.log přes GET /v0/log/tail. Bez zdroje oba.",
                Handler = c => c.Run(RunLog(c))
            });

            // //tp <patro>: přesun na patro přes server (výtah), hráč se nejdřív postaví k výtahu. Server rozhodne a vrátí důvod odmítnutí.
            r.Register(new ConsoleCommand
            {
                Name = "tp", Usage = "<patro>", MinArgs = 1, MaxArgs = 1,
                Summary = "přesun na patro (přes výtah, server rozhoduje)",
                Detail = "Číslo patra 0..N. Totéž, co výběr patra u dveří výtahu, ale odkudkoli.",
                Handler = c => c.Run(RunTp(c))
            });

            DashCommands.Register(r);

            return r;
        }

        // ------------------------------------------------------------------ handlers

        static void Help(ConsoleCall c)
        {
            if (c.Args.Length == 1)
            {
                string name = c.Args[0].TrimStart('/');
                var cmd = c.Registry.Find(name);
                if (cmd == null) { c.Err("neznámý příkaz '" + c.Args[0] + "'" + SuggestText(c.Registry, name)); return; }
                var one = new List<string>
                {
                    ConsoleParser.Prefix + cmd.Name + (cmd.Usage.Length > 0 ? " " + cmd.Usage : ""),
                    "",
                    cmd.Summary
                };
                if (cmd.Detail.Length > 0) { one.Add(""); one.Add(cmd.Detail); }
                if (cmd.NeedsZonio) { one.Add(""); one.Add("Jen v Realitě 1 (Zonio lab); v Realitě 2: 'Realita 2: Zonio lab není aktivní'."); }
                c.Popup("//help " + cmd.Name, one);
                c.Ok("help " + cmd.Name);
                return;
            }
            var lines = new List<string>();
            int w = 0;
            for (int i = 0; i < c.Registry.All.Count; i++)
            {
                var k = c.Registry.All[i];
                w = Math.Max(w, (ConsoleParser.Prefix + k.Name + (k.Usage.Length > 0 ? " " + k.Usage : "")).Length);
            }
            for (int i = 0; i < c.Registry.All.Count; i++)
            {
                var k = c.Registry.All[i];
                lines.Add((ConsoleParser.Prefix + k.Name + (k.Usage.Length > 0 ? " " + k.Usage : "")).PadRight(w + 2) + k.Summary);
            }
            lines.Add("");
            lines.Add("Enter nebo F1 otevře konzoli, Esc zavře. Šipky nahoru/dolů = historie, kolečko/PgUp/PgDn = posun.");
            lines.Add("Argument s mezerou dej do uvozovek: \"a b\".  //help <příkaz> = podrobnosti.");
            c.Popup("//help", lines);
            c.Ok("help: " + c.Registry.All.Count + " příkazů (okno), //help <příkaz> = podrobnosti");
        }

        static string SuggestText(ConsoleRegistry reg, string typed)
        {
            string s = reg.Suggest(typed);
            return s != null ? " (myslel jsi //" + s + "?)" : "";
        }

        static void Status(ConsoleCall c)
        {
            var z = c.Zonio;
            var lines = new List<string>();
            string reality = z == null || !z.Probed ? "zjišťuje se" : (z.Reality1Enabled ? "1 (Zonio lab)" : "2 (bez Zonio labu)");
            lines.Add("Realita:      " + reality);
            lines.Add("Server:       " + (c.Boot.Client.WebSocketConnected ? "spojeno (WebSocket)" : "HTTP, WebSocket odpojen") + "  čas serveru " + (string.IsNullOrEmpty(c.Boot.Client.LastClockUtc) ? "-" : c.Boot.Client.LastClockUtc));
            lines.Add("Patro:        " + (c.Boot.Floor != null ? c.Boot.Floor.index + " (pás " + (string.IsNullOrEmpty(c.Boot.Floor.bandId) ? "-" : c.Boot.Floor.bandId) + ", " + c.Boot.Floor.elevation.ToString("F1", CultureInfo.InvariantCulture) + " m)" : "nenačteno"));
            string oneLine = "reality=" + (z != null && z.Probed ? (z.Reality1Enabled ? "1" : "2") : "?");
            if (z != null && z.Probed && z.Reality1Enabled)
            {
                var s = z.LatestState;
                var cap = z.Capabilities;
                lines.Add("Upstream:     " + (s != null ? s.connectionState : "(bez stavu)") + "  sync " + (s != null ? s.syncMode : "-") + "  druh " + cap.upstreamKind);
                lines.Add("Lab:          " + (s != null ? s.labActivityState : "-") + "  verdikt " + (s != null ? s.verdict : "-") + "  běh " + (s != null && !string.IsNullOrEmpty(s.runId) ? s.runId : "-"));
                lines.Add("Stavba:       canAssemble=" + (cap.canAssemble ? "ano" : "ne - " + c.Actions.RejectReason()) + "  canLinkHttp=" + cap.canLinkHttp + "  canLinkHome=" + cap.canLinkHome);
                var fams = z.Families;
                var fb = new StringBuilder();
                if (fams != null) for (int i = 0; i < fams.Length; i++) fb.Append(i > 0 ? ", " : "").Append(fams[i].id);
                lines.Add("Rodiny:       " + (fb.Length > 0 ? fb.ToString() : "(katalog prázdný)"));
                int free = c.Actions.FreeSlots().Count;
                int units = c.Actions.ActiveUnitCount(), links = c.Actions.ActiveLinkCount();
                lines.Add("Jednotky:     " + units + "  vazby: " + links + "  volných slotů na patře: " + free);
                oneLine += " upstream=" + (s != null ? s.connectionState : "-") + " canAssemble=" + (cap.canAssemble ? "ano" : "ne(" + c.Actions.RejectReason() + ")")
                    + " jednotek=" + units + " vazeb=" + links + " volných slotů=" + free;
            }
            c.Popup("//status", lines);
            c.Ok(oneLine);
        }

        static void Units(ConsoleCall c)
        {
            var z = c.Zonio;
            var rows = new List<string[]>();
            rows.Add(new[] { "id", "rodina", "slot", "stav" });
            int removed = 0;
            for (int i = 0; i < z.Units.Count; i++)
            {
                var u = z.Units[i];
                if (u == null) continue;
                if (string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) { removed++; continue; }
                string slotLabel = ConsoleActions.SlotLabel(u);
                if (z.TryGetUnitMount(u.unitId, out var mountLink) && mountLink != null && !string.IsNullOrEmpty(mountLink.mountId))
                {
                    slotLabel = mountLink.mountId;
                }
                rows.Add(new[] { u.unitId, u.family, slotLabel, u.lifecycleState + (string.IsNullOrEmpty(u.schemaError) ? "" : " (schema: " + u.schemaError + ")") });
            }
            var lines = new List<string>();
            FormatTable(rows, lines);
            if (z.CurrentMounts != null && z.CurrentMounts.fixtures != null && z.CurrentMounts.fixtures.Length > 0)
            {
                lines.Add("");
                var fxs = new List<string[]>();
                fxs.Add(new[] { "spawnId", "definice", "cíl", "stav" });
                for (int i = 0; i < z.CurrentMounts.fixtures.Length; i++)
                {
                    var fx = z.CurrentMounts.fixtures[i];
                    if (fx == null) continue;
                    string tgt = !string.IsNullOrEmpty(fx.openingId) ? fx.openingId : (!string.IsNullOrEmpty(fx.slotId) ? fx.slotId : fx.targetKind);
                    fxs.Add(new[] { fx.spawnId, fx.definitionId, tgt, fx.placementState + " rev=" + fx.revision });
                }
                FormatTable(fxs, lines);
            }
            lines.Add("");
            int linkCount = 0;
            var ls = new List<string[]>();
            ls.Add(new[] { "vazba", "druh", "zdroj -> cíl", "stav" });
            for (int i = 0; i < z.Links.Count; i++)
            {
                var l = z.Links[i];
                if (l == null || string.Equals(l.state, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                linkCount++;
                // a link whose unit is gone is shown as such instead of silently counting as a live link (WI-055 finding: "Links: 1" after remove)
                bool orphan = IsRemovedOrMissing(z, l.sourceUnitId) || (!string.IsNullOrEmpty(l.targetUnitId) && IsRemovedOrMissing(z, l.targetUnitId));
                ls.Add(new[] { l.linkId, l.kind, l.sourceUnitId + " -> " + (string.IsNullOrEmpty(l.targetUnitId) ? "(home)" : l.targetUnitId), l.state + (orphan ? " (jednotka odebrána)" : "") });
            }
            if (linkCount > 0) FormatTable(ls, lines); else lines.Add("Vazby: žádné.");
            if (removed > 0) lines.Add("(" + removed + " odebraných jednotek se nezobrazuje)");
            c.Popup("//units", lines);
            c.Ok("units: " + (rows.Count - 1) + " jednotek, " + linkCount + " vazeb (okno)");
        }

        static bool IsRemovedOrMissing(ZonioWorkshopClient z, string unitId)
        {
            for (int i = 0; i < z.Units.Count; i++)
                if (z.Units[i] != null && string.Equals(z.Units[i].unitId, unitId, StringComparison.Ordinal))
                    return string.Equals(z.Units[i].lifecycleState, "removed", StringComparison.OrdinalIgnoreCase);
            return true;
        }

        /// <summary>Monospace table: columns padded to the widest cell.</summary>
        static void FormatTable(List<string[]> rows, List<string> into)
        {
            int cols = rows[0].Length;
            var w = new int[cols];
            for (int r = 0; r < rows.Count; r++) for (int k = 0; k < cols; k++) w[k] = Math.Max(w[k], (rows[r][k] ?? "").Length);
            for (int r = 0; r < rows.Count; r++)
            {
                var sb = new StringBuilder();
                for (int k = 0; k < cols; k++) { sb.Append((rows[r][k] ?? "").PadRight(w[k])); if (k < cols - 1) sb.Append("  "); }
                into.Add(sb.ToString().TrimEnd());
                if (r == 0) into.Add(new string('-', Math.Min(sb.Length, 110)));
            }
        }

        static IEnumerator RunSpawn(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.Spawn(c.Args[0], c.Args.Length > 1 ? c.Args[1] : null, r);
            c.Report(r);
        }

        static IEnumerator RunSpawnHeld(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.SpawnHeld(c.Args[0], r);
            c.Report(r);
        }

        static IEnumerator RunGrab(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.GrabOrReleaseByKey(c.Args[0], "grab", r);
            c.Report(r);
        }

        static IEnumerator RunReleaseHold(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.GrabOrReleaseByKey(c.Args[0], "release-hold", r);
            c.Report(r);
        }

        static IEnumerator RunRemove(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.Remove(c.Args[0], r);
            c.Report(r);
        }

        static IEnumerator RunLink(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.Link(c.Args[0], c.Args[1], r);
            c.Report(r);
        }

        static IEnumerator RunUnlink(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.Unlink(c.Args[0], r);
            c.Report(r);
        }

        static IEnumerator RunAssign(ConsoleCall c)
        {
            var r = new ActionResult();
            yield return c.Actions.Assign(c.Args[0], c.Args[1], r);
            c.Report(r);
        }

        /// <summary>
        /// //control: POST /v0/zonio/units/{id}/control through <see cref="ZonioWorkshopClient.ControlUnit"/>. The outcome (HTTP status + server answer or error)
        /// goes to the chat AND to the UI log ("http" category): a refused or lost command must never be silent (brief WI-065 rework 1).
        /// </summary>
        static IEnumerator RunControl(ConsoleCall c)
        {
            // needAssemble=false: a read-only upstream is the server's call (it answers with the reason, shown below), not a client-side guess
            string gate = c.Actions.GateError(false);
            if (gate != null) { c.Err(gate); yield break; }
            string err;
            var u = c.Actions.FindUnit(c.Args[0], out err);
            if (u == null) { c.Err(err); yield break; }
            string cmd = string.Join(" ", c.Args, 1, c.Args.Length - 1).Trim();
            if (cmd.Length == 0) { c.Err("control: chybí příkaz (např. bme temp 22.5)"); yield break; }

            HttpResult<ZonioUnitControlResponse> res = null;
            bool posted = false;
            c.Zonio.ControlUnit(u.unitId, cmd, x => { res = x; posted = true; });
            float t0 = Time.realtimeSinceStartup;
            while (!posted && Time.realtimeSinceStartup - t0 < ControlTimeoutS) yield return null;

            if (!posted || res == null)
            {
                WorkshopUiLog.Warn("http", "control " + u.unitId + " \"" + cmd + "\" no answer after " + ControlTimeoutS.ToString("F0") + " s");
                c.Err("control " + u.unitId + ": server neodpověděl do " + ControlTimeoutS.ToString("F0") + " s");
                yield break;
            }
            if (!res.Ok)
            {
                string why = res.Error ?? "(bez textu)";
                WorkshopUiLog.Warn("http", "control " + u.unitId + " \"" + cmd + "\" HTTP " + res.Status + " " + why);
                c.Err("control " + u.unitId + " \"" + cmd + "\": HTTP " + res.Status + " " + why);
                yield break;
            }
            var b = res.Body;
            string line = u.unitId + " \"" + cmd + "\": HTTP " + res.Status + " " + b.status + (b.replayed ? " (replayed)" : "")
                + (string.IsNullOrEmpty(b.sentUtc) ? "" : " " + b.sentUtc) + (string.IsNullOrEmpty(b.idempotencyKey) ? "" : " key=" + b.idempotencyKey);
            WorkshopUiLog.Info("http", "control " + line);
            c.View.Remember(u.unitId, "", "");
            c.Ok("control " + line + " (účinek v telemetrii)");
        }

        public const float ControlTimeoutS = 15f;       // návrh, nezměřeno

        static void Values(ConsoleCall c)
        {
            string gate = c.Actions.GateError(false);
            if (gate != null) { c.Err(gate); return; }
            string err;
            var u = c.Actions.FindUnit(c.Args[0], out err);
            if (u == null) { c.Err(err); return; }
            var lines = new List<string>
            {
                "Jednotka:   " + u.unitId + "  (" + u.family + ", " + (string.IsNullOrEmpty(u.displayLabel) ? "-" : u.displayLabel) + ")",
                "Stav:       " + u.lifecycleState + "  původ " + u.origin + "  provision " + u.provisionMode,
                "Slot:       " + ConsoleActions.SlotLabel(u),
                "Topic:      " + (string.IsNullOrEmpty(u.baseTopic) ? "-" : u.baseTopic),
                "MAC:        " + (string.IsNullOrEmpty(u.mac) ? "-" : u.mac) + "  gate " + u.gatePort + "  ap " + u.apCtrlPort,
                "Home:       " + (string.IsNullOrEmpty(u.homeUnitId) ? "-" : u.homeUnitId),
                "Změněno:    " + (string.IsNullOrEmpty(u.updatedUtc) ? "-" : u.updatedUtc)
            };
            if (!string.IsNullOrEmpty(u.schemaError)) lines.Add("Schema:     " + u.schemaError);

            string q = ZonioTelemetryText.QualityOf(u);
            string ts = string.IsNullOrEmpty(u.lastTelemetryUtc) ? "-" : u.lastTelemetryUtc;
            lines.Add("");
            lines.Add("Telemetrie: " + ZonioTelemetryText.QualityWord(q) + "   čas " + ts);
            var sb = new StringBuilder(96);
            if (q == ZonioTelemetryQuality.Unreadable)
            {
                lines.Add("  data jsou nečitelná (unreadable) — žádná hodnota se neukazuje (nikdy 0).");
            }
            else if (q == ZonioTelemetryQuality.Fault)
            {
                lines.Add("  porucha jednotky (fault) — žádná hodnota se neukazuje (nikdy 0).");
            }
            else
            {
                if (q == ZonioTelemetryQuality.Stale)
                    lines.Add("  pozor: zastaralá data (stale) — poslední známé hodnoty:");
                if (u.values == null || u.values.Length == 0)
                {
                    lines.Add("  (zatím žádné metriky)");
                }
                else
                {
                    for (int i = 0; i < u.values.Length; i++)
                    {
                        var m = u.values[i];
                        if (m == null) continue;
                        sb.Length = 0;
                        sb.Append("  ").Append(m.key).Append(" = ");
                        ZonioTelemetryText.AppendMetricValue(sb, m);
                        if (!string.IsNullOrEmpty(m.updatedUtc)) sb.Append("   (").Append(m.updatedUtc).Append(')');
                        lines.Add(sb.ToString());
                    }
                }
                if (u.actuators != null && u.actuators.Length > 0)
                {
                    lines.Add("Aktuátory:");
                    for (int i = 0; i < u.actuators.Length; i++)
                    {
                        var a = u.actuators[i];
                        if (a == null) continue;
                        sb.Length = 0;
                        sb.Append("  ");
                        ZonioTelemetryText.AppendActuator(sb, a);
                        if (a.controllable) sb.Append("  [ovladatelné]");
                        lines.Add(sb.ToString());
                    }
                }
            }

            c.Popup("//values " + u.unitId, lines);
            sb.Length = 0;
            sb.Append("values ").Append(u.unitId).Append(": ").Append(ZonioTelemetryText.QualityWord(q));
            if ((q == ZonioTelemetryQuality.Ok || q == ZonioTelemetryQuality.Stale) && u.values != null && u.values.Length > 0)
            {
                int shown = 0;
                for (int i = 0; i < u.values.Length && shown < 3; i++)
                {
                    var m = u.values[i];
                    if (m == null) continue;
                    sb.Append(shown == 0 ? "  " : ", ").Append(m.key).Append('=');
                    ZonioTelemetryText.AppendMetricValue(sb, m);
                    shown++;
                }
            }
            sb.Append(" (okno)");
            c.Ok(sb.ToString());
        }

        static IEnumerator RunLog(ConsoleCall c)
        {
            int n = LogDefaultLines; bool client = true, server = true; bool sourceGiven = false;
            for (int i = 0; i < c.Args.Length; i++)
            {
                string a = c.Args[i].ToLowerInvariant();
                int parsed;
                if (int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    if (parsed < 1 || parsed > LogMaxLines) { c.Err("log: n musí být 1.." + LogMaxLines); yield break; }
                    n = parsed;
                }
                else if (a == "client" || a == "server")
                {
                    if (sourceGiven) { c.Err("log: zdroj jen jednou (client|server)"); yield break; }
                    sourceGiven = true; client = a == "client"; server = a == "server";
                }
                else { c.Err("log: nerozumím '" + c.Args[i] + "'. Použití: //log [n] [client|server]"); yield break; }
            }

            var lines = new List<string>();
            int got = 0;
            if (client)
            {
                string path = WorkshopUiLog.FilePath;
                lines.Add("== klient: " + (string.IsNullOrEmpty(path) ? "(log není zapnutý: chybí -logFile / --workshop-ui-log)" : Path.GetFileName(path)) + " ==");
                if (!string.IsNullOrEmpty(path))
                {
                    var tail = ConsoleLogReader.Tail(path, n);
                    lines.AddRange(tail);
                    got += tail.Count;
                    if (tail.Count == 0) lines.Add("(prázdný)");
                }
            }
            if (server)
            {
                if (lines.Count > 0) lines.Add("");
                LogTailDto dto = null; string herr = null;
                yield return c.Boot.Client.Get<LogTailDto>("/v0/log/tail?n=" + n, r => { dto = r.Body; herr = r.Error; });
                if (dto == null) lines.Add("== server: nedostupný: " + (herr ?? "bez odpovědi") + " ==");
                else if (!dto.available) lines.Add("== server: žádný request log (server běží bez --log-dir / s vypnutým logem) ==");
                else
                {
                    lines.Add("== server: " + dto.file + " ==");
                    for (int i = 0; i < dto.lines.Length; i++) lines.Add(dto.lines[i]);
                    got += dto.lines.Length;
                    if (dto.lines.Length == 0) lines.Add("(prázdný)");
                }
            }
            c.Popup("//log " + n + (sourceGiven ? (client ? " client" : " server") : ""), lines);
            c.Ok("log: " + got + " řádků (okno)");
        }

        static IEnumerator RunTp(ConsoleCall c)
        {
            int floor;
            if (!int.TryParse(c.Args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out floor)) { c.Err("tp: patro musí být celé číslo, ne '" + c.Args[0] + "'"); yield break; }
            bool ok = false; string text = "";
            yield return c.Boot.TeleportToFloor(floor, (o, t) => { ok = o; text = t; });
            if (ok) c.Ok("tp " + text); else c.Err("tp: " + text);
        }
    }

    /// <summary>Body of GET /v0/log/tail (server LogTailResponse, WI-056).</summary>
    [Serializable]
    public sealed class LogTailDto
    {
        public string file = "";
        public bool available;
        public int count;
        public string[] lines = new string[0];
    }

    /// <summary>Tail of a text file that another writer keeps open (the UI log): the last bytes are read, never the whole file.</summary>
    public static class ConsoleLogReader
    {
        const int MaxBytes = 256 * 1024;      // návrh, nezměřeno: 200 lines of ~130 chars fit many times over

        public static List<string> Tail(string path, int n)
        {
            var result = new List<string>();
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start = Math.Max(0, fs.Length - MaxBytes);
                    fs.Seek(start, SeekOrigin.Begin);
                    string text;
                    using (var sr = new StreamReader(fs, Encoding.UTF8)) text = sr.ReadToEnd();
                    string[] all = text.Split('\n');
                    int first = start > 0 ? 1 : 0;      // the first line may be cut when we started inside the file
                    var keep = new List<string>();
                    for (int i = first; i < all.Length; i++) { string l = all[i].TrimEnd('\r'); if (l.Length > 0) keep.Add(l); }
                    int from = Math.Max(0, keep.Count - n);
                    for (int i = from; i < keep.Count; i++) result.Add(keep[i]);
                }
            }
            catch (IOException e) { result.Add("(log nejde přečíst: " + e.Message + ")"); }
            return result;
        }
    }
}
