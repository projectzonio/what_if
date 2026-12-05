using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>Outcome of one console action (set by a coroutine of <see cref="ConsoleActions"/>; <see cref="Done"/> flips last).</summary>
    public sealed class ActionResult
    {
        public bool Done;
        public bool Ok;
        public string Message = "";
        public string UnitId = "";
        public string LinkId = "";
        public string SlotId = "";
        public string SpawnId = "";
        public long Revision;
        public ZonioAssemblyRequestResponse Request;

        public void Succeed(string message) { Ok = true; Message = message ?? ""; Done = true; }
        public void Fail(string message) { Ok = false; Message = message ?? ""; Done = true; }
    }

    /// <summary>
    /// The service layer behind the console (WI-056). The right-hand panels (ZonioBuildPanel / ZonioHudPanel) are gone: build, remove, link, unlink and
    /// assign live here ONCE and go through <see cref="ZonioWorkshopClient"/> (the same POST /v0/zonio/* path the buttons used). Every method is a coroutine that
    /// ends in an <see cref="ActionResult"/>; a refusal carries the reason the player has to read (read-only upstream, no free slot, unknown unit, ...).
    /// </summary>
    public sealed class ConsoleActions
    {
        public const float RequestTimeoutS = 30f;      // návrh, nezměřeno: how long a command waits for confirmed/rejected before it says "still pending"
        const float PostTimeoutS = 40f;                // návrh, nezměřeno: HTTP timeout of WorkshopClient is shorter; this only guards a callback that never comes
        const float PollEveryS = 2f;                   // návrh, nezměřeno: fallback poll when the WebSocket status event does not arrive

        readonly WorkshopBootstrap _boot;

        public ConsoleActions(WorkshopBootstrap boot) { _boot = boot; }

        ZonioWorkshopClient Zonio { get { return _boot.Zonio; } }

        // ---------------------------------------------------------------- gates

        /// <summary>Null when Zonio commands may run; otherwise the sentence the player reads. <paramref name="needAssemble"/>: the command writes (build/remove/link).</summary>
        public string GateError(bool needAssemble)
        {
            var z = Zonio;
            if (z == null) return "Zonio klient neběží";
            if (!z.Probed) return "Zonio lab se ještě zjišťuje (probe), zkus to za chvíli";
            if (!z.Reality1Enabled) return "Realita 2: Zonio lab není aktivní";
            if (needAssemble && (z.Capabilities == null || !z.Capabilities.canAssemble)) return "read-only: " + RejectReason();
            return null;
        }

        public string RejectReason()
        {
            var c = Zonio != null ? Zonio.Capabilities : null;
            if (c == null) return "upstream-readonly";
            return string.IsNullOrEmpty(c.rejectReason) ? "upstream-readonly (upstream " + c.upstreamKind + ")" : c.rejectReason + " (upstream " + c.upstreamKind + ")";
        }

        // ---------------------------------------------------------------- lookups

        static bool IsActive(ZonioUnitDescriptor u)
        {
            return u != null && !string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsActive(ZonioUnitLinkDef l)
        {
            return l != null && !string.Equals(l.state, "removed", StringComparison.OrdinalIgnoreCase);
        }

        public int ActiveUnitCount()
        {
            int n = 0; var us = Zonio.Units;
            for (int i = 0; i < us.Count; i++) if (IsActive(us[i])) n++;
            return n;
        }

        public int ActiveLinkCount()
        {
            int n = 0; var ls = Zonio.Links;
            for (int i = 0; i < ls.Count; i++) if (IsActive(ls[i])) n++;
            return n;
        }

        /// <summary>Unit by exact id, else by unique id prefix. Error text names the candidates when it is ambiguous.</summary>
        public ZonioUnitDescriptor FindUnit(string key, out string error)
        {
            error = null;
            var us = Zonio.Units;
            ZonioUnitDescriptor prefixHit = null; int prefixHits = 0;
            for (int i = 0; i < us.Count; i++)
            {
                var u = us[i];
                if (!IsActive(u)) continue;
                if (string.Equals(u.unitId, key, StringComparison.OrdinalIgnoreCase)) return u;
                if (u.unitId.StartsWith(key, StringComparison.OrdinalIgnoreCase)) { prefixHit = u; prefixHits++; }
            }
            if (prefixHits == 1) return prefixHit;
            error = prefixHits > 1 ? "jednotka '" + key + "' není jednoznačná (" + prefixHits + " shod), napiš celé id" : "neznámá jednotka '" + key + "' (//units)";
            return null;
        }

        /// <summary>Finds an active unit by exact <c>unitId</c>, exact <c>spawnId</c>, or unique prefix of either.</summary>
        public ZonioUnitDescriptor FindUnitOrSpawn(string key, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(key)) { error = "chybí unitId nebo spawnId"; return null; }
            var us = Zonio.Units;
            ZonioUnitDescriptor prefixHit = null; int prefixHits = 0;
            for (int i = 0; i < us.Count; i++)
            {
                var u = us[i];
                if (!IsActive(u)) continue;
                if (string.Equals(u.unitId, key, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(u.spawnId) && string.Equals(u.spawnId, key, StringComparison.OrdinalIgnoreCase)))
                    return u;
                if (u.unitId.StartsWith(key, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(u.spawnId) && u.spawnId.StartsWith(key, StringComparison.OrdinalIgnoreCase)))
                {
                    prefixHit = u;
                    prefixHits++;
                }
            }
            if (prefixHits == 1) return prefixHit;
            error = prefixHits > 1 ? "výskyt '" + key + "' není jednoznačný (" + prefixHits + " shod)" : "neznámý výskyt '" + key + "' (//units)";
            return null;
        }

        public ZonioUnitLinkDef FindLink(string key, out string error)
        {
            error = null;
            var ls = Zonio.Links;
            ZonioUnitLinkDef prefixHit = null; int prefixHits = 0;
            for (int i = 0; i < ls.Count; i++)
            {
                var l = ls[i];
                if (!IsActive(l) || string.IsNullOrEmpty(l.linkId)) continue;
                if (string.Equals(l.linkId, key, StringComparison.OrdinalIgnoreCase)) return l;
                if (l.linkId.StartsWith(key, StringComparison.OrdinalIgnoreCase)) { prefixHit = l; prefixHits++; }
            }
            if (prefixHits == 1) return prefixHit;
            error = prefixHits > 1 ? "vazba '" + key + "' není jednoznačná (" + prefixHits + " shod)" : "neznámá vazba '" + key + "' (//units vypíše i vazby)";
            return null;
        }

        /// <summary>Slots of the current floor that no active unit occupies.</summary>
        public List<SlotDef> FreeSlots()
        {
            var free = new List<SlotDef>();
            var floor = _boot.Floor;
            if (floor == null || floor.slots == null) return free;
            var us = Zonio.Units;
            for (int i = 0; i < floor.slots.Length; i++)
            {
                var s = floor.slots[i];
                if (s == null || string.IsNullOrEmpty(s.id)) continue;
                bool taken = false;
                for (int j = 0; j < us.Count && !taken; j++)
                {
                    var u = us[j];
                    taken = IsActive(u) && u.placement != null && u.placement.floorIndex == floor.index
                        && string.Equals(u.placement.slotId, s.id, StringComparison.Ordinal);
                }
                if (!taken) free.Add(s);
            }
            return free;
        }

        public static string SlotLabel(ZonioUnitDescriptor u)
        {
            if (u == null || u.placement == null || string.IsNullOrEmpty(u.placement.slotId)) return "-";
            return u.placement.slotId;      // the floor generator already names slots "f<patro>-s<n>" (BuildingGenerator.AddSlot)
        }

        // ---------------------------------------------------------------- actions (coroutines)

        /// <summary>//spawn: build a unit of <paramref name="familyKey"/> in <paramref name="slotKey"/> (null/empty = first free slot of the current floor).</summary>
        public IEnumerator Spawn(string familyKey, string slotKey, ActionResult r)
        {
            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            var fams = Zonio.Families;
            ZonioUnitFamilyDef fam = null;
            if (fams != null) for (int i = 0; i < fams.Length && fam == null; i++) if (string.Equals(fams[i].id, familyKey, StringComparison.OrdinalIgnoreCase)) fam = fams[i];
            if (fam == null)
            {
                var sb = new StringBuilder();
                if (fams != null) for (int i = 0; i < fams.Length; i++) sb.Append(i > 0 ? ", " : "").Append(fams[i].id);
                r.Fail("neznámá rodina '" + familyKey + "'" + (sb.Length > 0 ? "; známé: " + sb : " (katalog rodin je prázdný)"));
                yield break;
            }
            if (_boot.Floor == null || _boot.Header == null) { r.Fail("patro ještě není načtené"); yield break; }

            var free = FreeSlots();
            SlotDef slot = null;
            if (!string.IsNullOrEmpty(slotKey))
            {
                var all = _boot.Floor.slots;
                bool exists = false;
                if (all != null) for (int i = 0; i < all.Length; i++) if (all[i] != null && string.Equals(all[i].id, slotKey, StringComparison.OrdinalIgnoreCase)) exists = true;
                if (!exists) { r.Fail("slot '" + slotKey + "' na patře " + _boot.CurrentIndex + " neexistuje"); yield break; }
                for (int i = 0; i < free.Count && slot == null; i++) if (string.Equals(free[i].id, slotKey, StringComparison.OrdinalIgnoreCase)) slot = free[i];
                if (slot == null) { r.Fail("slot '" + slotKey + "' je obsazený"); yield break; }
            }
            else
            {
                if (free.Count == 0) { r.Fail("žádný volný slot na patře " + _boot.CurrentIndex); yield break; }
                slot = free[0];
            }

            bool provision = fam.requiresGateProvisioning || string.Equals(fam.mode, "gate", StringComparison.OrdinalIgnoreCase);
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            Zonio.CreateUnit(fam.id, slot, _boot.Floor, _boot.Header.id, provision, provision, null, x => { res = x; posted = true; });
            yield return WaitPosted(() => posted);
            yield return Await(res, r);
            if (!r.Ok) yield break;
            ExtractIdentity(r, out string uid, out string sid, out long rev);
            r.UnitId = uid; r.SpawnId = sid; r.Revision = rev; r.SlotId = slot.id;
            string extra = !string.IsNullOrEmpty(sid) ? " spawn=" + sid + (rev > 0 ? " rev=" + rev : "") : "";
            r.Succeed((string.IsNullOrEmpty(uid) ? "(id neznámé)" : uid) + " " + fam.id + " " + slot.id + extra);
        }

        /// <summary>//spawn_id: creates a held unit or fixture from a definitionId or familyId without occupying a slot yet (WI-086/WI-087).</summary>
        public IEnumerator SpawnHeld(string definitionKey, ActionResult r)
        {
            if (_boot.Floor == null || _boot.Header == null) { r.Fail("patro ještě není načtené"); yield break; }

            if (TryResolveFixtureDefinition(definitionKey, out string fxDefId))
            {
                if (Zonio == null) { r.Fail("Zonio klient neběží"); yield break; }
                HttpResult<WorkshopFixtureResponse> fxRes = null;
                bool fxPosted = false;
                Zonio.CreateHeldFixture(fxDefId, _boot.Floor, _boot.Header.id, "player", null, x => { fxRes = x; fxPosted = true; });
                yield return WaitPosted(() => fxPosted);
                if (fxRes == null) { r.Fail("server neodpověděl"); yield break; }
                if (!fxRes.Ok || fxRes.Body == null) { r.Fail(DescribeFixtureHttpError(fxRes)); yield break; }
                var b = fxRes.Body;
                r.UnitId = b.spawnId;
                r.SpawnId = b.spawnId;
                r.Revision = b.revision;
                r.Succeed("held " + b.spawnId + " def=" + b.definitionId + " spawn=" + b.spawnId + " rev=" + b.revision);
                yield break;
            }

            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            if (!ResolveDefinition(definitionKey, out ZonioUnitFamilyDef fam, out string defId, out string err))
            {
                r.Fail(err);
                yield break;
            }

            bool provision = fam.requiresGateProvisioning || string.Equals(fam.mode, "gate", StringComparison.OrdinalIgnoreCase);
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            Zonio.CreateHeldUnit(fam.id, defId, _boot.Floor, _boot.Header.id, provision, provision, "player", null, x => { res = x; posted = true; });
            yield return WaitPosted(() => posted);
            yield return Await(res, r);
            if (!r.Ok) yield break;
            ExtractIdentity(r, out string uid, out string sid, out long rev);
            r.UnitId = uid; r.SpawnId = sid; r.Revision = rev;
            string extra = !string.IsNullOrEmpty(sid) ? " spawn=" + sid + (rev > 0 ? " rev=" + rev : "") : "";
            r.Succeed("held " + (string.IsNullOrEmpty(uid) ? "(id neznámé)" : uid) + " def=" + defId + extra);
        }

        public static bool TryResolveFixtureDefinition(string key, out string canonicalDefinitionId)
        {
            canonicalDefinitionId = "";
            if (string.IsNullOrEmpty(key)) return false;
            switch (key.Trim().ToLowerInvariant())
            {
                case "window":
                case "window.facade.v0":
                    canonicalDefinitionId = "window.facade.v0";
                    return true;
                case "luminaire":
                case "luminaire.ceiling.v0":
                case "fixture.luminaire.v0":
                    canonicalDefinitionId = "luminaire.ceiling.v0";
                    return true;
                case "touch_anchor":
                case "touch_anchor.wall.v0":
                case "wall_touch":
                    canonicalDefinitionId = "touch_anchor.wall.v0";
                    return true;
                default:
                    return false;
            }
        }

        public IEnumerator MutateFixturePlacement(
            string spawnId,
            string operation,
            string targetKind,
            string openingId,
            string slotId,
            double x,
            double y,
            double z,
            double yawDeg,
            long expectedRevision,
            ActionResult r)
        {
            if (Zonio == null) { r.Fail("Zonio klient neběží"); yield break; }
            if (_boot.Floor == null || _boot.Header == null) { r.Fail("patro ještě není načtené"); yield break; }
            HttpResult<WorkshopFixtureResponse> res = null;
            bool posted = false;
            Zonio.MutateFixturePlacement(spawnId, operation, targetKind, openingId, slotId, _boot.Header.id, _boot.Floor.index, x, y, z, yawDeg, expectedRevision, "player", null, v => { res = v; posted = true; });
            yield return WaitPosted(() => posted);
            if (res == null) { r.Fail("server neodpověděl"); yield break; }
            if (!res.Ok || res.Body == null) { r.Fail(DescribeFixtureHttpError(res)); yield break; }
            var b = res.Body;
            r.UnitId = b.spawnId;
            r.SpawnId = b.spawnId;
            r.Revision = b.revision;
            r.SlotId = !string.IsNullOrEmpty(openingId) ? openingId : slotId;
            r.Succeed(operation + " " + b.spawnId + " spawn=" + b.spawnId + " rev=" + b.revision);
        }

        public IEnumerator MutatePlacementToAnchor(
            string unitOrSpawnKey,
            string operation,
            string targetKind,
            string openingId,
            string mountId,
            string parentSpawnId,
            double x,
            double y,
            double z,
            double yawDeg,
            long expectedRevision,
            ActionResult r)
        {
            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            var u = FindUnitOrSpawn(unitOrSpawnKey, out string err);
            if (u == null) { r.Fail(err); yield break; }
            if (_boot.Floor == null || _boot.Header == null) { r.Fail("patro ještě není načtené"); yield break; }

            long revToSend = expectedRevision > 0 ? expectedRevision : u.revision;
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            Zonio.MutatePlacementToAnchor(
                u.unitId,
                operation,
                targetKind,
                openingId,
                mountId,
                parentSpawnId,
                _boot.Header.id,
                _boot.Floor.index,
                x, y, z, yawDeg,
                "player",
                revToSend,
                u.generation ?? "",
                null,
                v => { res = v; posted = true; });
            yield return WaitPosted(() => posted);
            yield return Await(res, r);
            if (!r.Ok) yield break;
            ExtractIdentity(r, out string uid, out string sid, out long newRev);
            if (string.IsNullOrEmpty(uid)) uid = u.unitId;
            if (string.IsNullOrEmpty(sid)) sid = u.spawnId;
            r.UnitId = uid;
            r.SpawnId = sid;
            r.Revision = newRev;
            r.SlotId = !string.IsNullOrEmpty(mountId) ? mountId : openingId;
            r.Succeed(operation + " " + uid + " " + r.SlotId + " spawn=" + sid + (newRev > 0 ? " rev=" + newRev : ""));
        }

        public IEnumerator GrabOrReleaseByKey(string key, string operation, ActionResult r)
        {
            var u = FindUnitOrSpawn(key, out _);
            if (u != null)
            {
                yield return MutatePlacement(u.unitId, operation, null, 0, r);
                yield break;
            }
            var fx = Zonio != null ? Zonio.FindFixture(key) : null;
            if (fx != null)
            {
                yield return MutateFixturePlacement(fx.spawnId, operation, "", "", "", 0, 0, 0, 0, fx.revision, r);
                yield break;
            }
            r.Fail("neznámý výskyt '" + key + "' (//units)");
        }

        static string DescribeFixtureHttpError(HttpResult<WorkshopFixtureResponse> res)
        {
            string raw = res.Error ?? ("HTTP " + res.Status);
            string code = JsonField(raw, "error"), msg = JsonField(raw, "message");
            if (code.Length == 0) return raw;
            return code + (msg.Length > 0 ? ": " + msg : "");
        }

        /// <summary>Authoritative placement mutation (grab / place / move / release-hold) via WI-084 endpoint.</summary>
        public IEnumerator MutatePlacement(string unitOrSpawnKey, string operation, SlotDef slot, long expectedRevision, ActionResult r, string idempotencyKey = null)
        {
            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            var u = FindUnitOrSpawn(unitOrSpawnKey, out string err);
            if (u == null) { r.Fail(err); yield break; }
            if (_boot.Floor == null || _boot.Header == null) { r.Fail("patro ještě není načtené"); yield break; }

            long revToSend = expectedRevision > 0 ? expectedRevision : u.revision;
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            Zonio.MutatePlacement(
                u.unitId,
                operation,
                slot,
                slot != null ? _boot.Floor : null,
                _boot.Header.id,
                "player",
                revToSend,
                u.generation ?? "",
                idempotencyKey,
                x => { res = x; posted = true; });
            yield return WaitPosted(() => posted);
            yield return Await(res, r);
            if (!r.Ok) yield break;
            ExtractIdentity(r, out string uid, out string sid, out long newRev);
            if (string.IsNullOrEmpty(uid)) uid = u.unitId;
            if (string.IsNullOrEmpty(sid)) sid = u.spawnId;
            r.UnitId = uid;
            r.SpawnId = sid;
            r.Revision = newRev;
            r.SlotId = slot != null ? slot.id : "";
            string slotText = slot != null ? " " + slot.id : "";
            string extra = !string.IsNullOrEmpty(sid) ? " spawn=" + sid + (newRev > 0 ? " rev=" + newRev : "") : "";
            r.Succeed(operation + " " + uid + slotText + extra);
        }

        void ExtractIdentity(ActionResult r, out string uid, out string sid, out long rev)
        {
            uid = r.Request != null ? r.Request.unitId : "";
            sid = r.Request != null ? r.Request.spawnId : "";
            rev = r.Request != null ? r.Request.revision : 0;
            if ((string.IsNullOrEmpty(sid) || rev <= 0) && !string.IsNullOrEmpty(uid))
            {
                var u = FindUnit(uid, out _);
                if (u != null)
                {
                    if (string.IsNullOrEmpty(sid)) sid = u.spawnId;
                    if (rev <= 0) rev = u.revision;
                }
            }
        }

        public bool ResolveDefinition(string key, out ZonioUnitFamilyDef fam, out string definitionId, out string error)
        {
            fam = null;
            definitionId = key ?? "";
            error = null;
            var fams = Zonio.Families;
            if (fams != null)
            {
                for (int i = 0; i < fams.Length; i++)
                {
                    if (string.Equals(fams[i].id, key, StringComparison.OrdinalIgnoreCase))
                    {
                        fam = fams[i];
                        definitionId = fam.id;
                        return true;
                    }
                }
            }
            var cat = Zonio.BoardCatalog;
            if (cat != null && cat.familyBindings != null && fams != null)
            {
                for (int i = 0; i < cat.familyBindings.Length; i++)
                {
                    var b = cat.familyBindings[i];
                    if (b == null) continue;
                    if (string.Equals(b.boardId, key, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(b.familyId, key, StringComparison.OrdinalIgnoreCase))
                    {
                        for (int j = 0; j < fams.Length; j++)
                        {
                            if (string.Equals(fams[j].id, b.familyId, StringComparison.OrdinalIgnoreCase))
                            {
                                fam = fams[j];
                                definitionId = string.IsNullOrEmpty(b.boardId) ? fam.id : b.boardId;
                                return true;
                            }
                        }
                    }
                }
            }
            var sb = new StringBuilder();
            if (fams != null) for (int i = 0; i < fams.Length; i++) sb.Append(i > 0 ? ", " : "").Append(fams[i].id);
            error = "neznámá definice/rodina '" + key + "'" + (sb.Length > 0 ? "; známé: " + sb : " (katalog rodin je prázdný)");
            return false;
        }

        /// <summary>//remove: removes the bridge links of the unit first (the server only removes link_bridge links, and a link left on a removed unit was the WI-055 finding), then the unit (or fixture).</summary>
        public IEnumerator Remove(string unitKey, ActionResult r)
        {
            var fx = Zonio != null ? Zonio.FindFixture(unitKey) : null;
            if (fx != null)
            {
                HttpResult<WorkshopFixtureResponse> fxRes = null;
                bool fxPosted = false;
                Zonio.RemoveFixture(fx.spawnId, "unity-console", null, x => { fxRes = x; fxPosted = true; });
                yield return WaitPosted(() => fxPosted);
                if (fxRes == null) { r.Fail("server neodpověděl"); yield break; }
                if (!fxRes.Ok || fxRes.Body == null) { r.Fail(DescribeFixtureHttpError(fxRes)); yield break; }
                r.UnitId = fx.spawnId;
                r.SpawnId = fx.spawnId;
                r.Succeed("odebráno " + fx.spawnId);
                yield break;
            }

            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            string err;
            var u = FindUnitOrSpawn(unitKey, out err);
            if (u == null) { r.Fail(err); yield break; }
            string uid = u.unitId;

            var mine = new List<ZonioUnitLinkDef>();
            var ls = Zonio.Links;
            for (int i = 0; i < ls.Count; i++)
            {
                var l = ls[i];
                if (IsActive(l) && string.Equals(l.kind, "link_bridge", StringComparison.Ordinal)
                    && (string.Equals(l.sourceUnitId, uid, StringComparison.Ordinal) || string.Equals(l.targetUnitId, uid, StringComparison.Ordinal))) mine.Add(l);
            }
            int linksRemoved = 0;
            for (int i = 0; i < mine.Count; i++)
            {
                var lr = new ActionResult();
                yield return UnlinkCore(mine[i].linkId, lr);
                if (!lr.Ok) { r.Fail("vazbu " + mine[i].linkId + " jednotky " + uid + " nešlo odebrat: " + lr.Message + " (jednotka zůstala)"); yield break; }
                linksRemoved++;
            }

            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            Zonio.RemoveUnit(uid, "unity-console", null, x => { res = x; posted = true; });
            yield return WaitPosted(() => posted);
            yield return Await(res, r);
            if (!r.Ok) yield break;
            r.UnitId = uid;
            r.Succeed("odebráno " + uid + (linksRemoved > 0 ? " (vazeb odebráno: " + linksRemoved + ")" : ""));
        }

        /// <summary>//link: bridge link source -&gt; target (home binding when the upstream has no direct bridge), like the old Link button.</summary>
        public IEnumerator Link(string srcKey, string dstKey, ActionResult r)
        {
            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            var c = Zonio.Capabilities;
            if (!c.canLinkHttp && !c.canLinkHome) { r.Fail("nepodporováno upstreamem: žádný typ vazby (canLinkHttp=false, canLinkHome=false)"); yield break; }
            string err;
            var src = FindUnit(srcKey, out err); if (src == null) { r.Fail(err); yield break; }
            var dst = FindUnit(dstKey, out err); if (dst == null) { r.Fail(err); yield break; }
            if (string.Equals(src.unitId, dst.unitId, StringComparison.Ordinal)) { r.Fail("zdroj a cíl jsou tatáž jednotka (" + src.unitId + ")"); yield break; }
            string kind = c.canLinkHttp ? "link_bridge" : "home_binding";
            var before = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Zonio.Links.Count; i++) if (Zonio.Links[i] != null) before.Add(Zonio.Links[i].linkId);

            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            Zonio.CreateLink(src.unitId, dst.unitId, kind, "", null, x => { res = x; posted = true; });
            yield return WaitPosted(() => posted);
            yield return Await(res, r);
            if (!r.Ok) yield break;

            // the link id appears with the units snapshot after confirmation; wait a moment for it, but do not fail the command when it is late
            string linkId = "";
            float t0 = Time.realtimeSinceStartup;
            while (linkId.Length == 0 && Time.realtimeSinceStartup - t0 < 5f)
            {
                var ls = Zonio.Links;
                for (int i = 0; i < ls.Count && linkId.Length == 0; i++)
                {
                    var l = ls[i];
                    if (IsActive(l) && !before.Contains(l.linkId) && l.sourceUnitId == src.unitId && l.targetUnitId == dst.unitId) linkId = l.linkId;
                }
                if (linkId.Length == 0) yield return null;
            }
            r.LinkId = linkId;
            r.Succeed((linkId.Length > 0 ? linkId : "(id vazby zatím neznámé)") + " " + src.unitId + " -> " + dst.unitId + " [" + kind + "]");
        }

        /// <summary>//unlink: removes one bridge link (the only kind the upstream can remove).</summary>
        public IEnumerator Unlink(string linkKey, ActionResult r)
        {
            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            if (!Zonio.Capabilities.canLinkHttp) { r.Fail("nepodporováno upstreamem: odebrání vazby umí jen link_bridge (canLinkHttp=false)"); yield break; }
            string err;
            var l = FindLink(linkKey, out err);
            if (l == null) { r.Fail(err); yield break; }
            if (!string.Equals(l.kind, "link_bridge", StringComparison.Ordinal)) { r.Fail("vazba " + l.linkId + " je " + l.kind + " a upstream umí odebrat jen link_bridge"); yield break; }
            yield return UnlinkCore(l.linkId, r);
            if (r.Ok) r.Succeed("odebráno " + l.linkId);
        }

        IEnumerator UnlinkCore(string linkId, ActionResult r)
        {
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            Zonio.RemoveLink(linkId, null, x => { res = x; posted = true; });
            yield return WaitPosted(() => posted);
            yield return Await(res, r);
            if (r.Ok) { r.LinkId = linkId; r.Succeed("odebráno " + linkId); }
        }

        /// <summary>
        /// //assign: gives the unit its function by binding it to a home device (<c>home.bind</c> through the server, ZonioControlClient.cs:731-752).
        /// Not every upstream can: without a configured HomeBridge (<c>canLinkHome=false</c>) the answer is a readable "nepodporováno upstreamem".
        /// </summary>
        public IEnumerator Assign(string unitKey, string home, ActionResult r)
        {
            string gate = GateError(true);
            if (gate != null) { r.Fail(gate); yield break; }
            if (!Zonio.Capabilities.canLinkHome)
            {
                r.Fail("nepodporováno upstreamem: HomeBridge není nastaven (canLinkHome=false, upstream " + Zonio.Capabilities.upstreamKind + ")");
                yield break;
            }
            string err;
            var u = FindUnit(unitKey, out err);
            if (u == null) { r.Fail(err); yield break; }
            var req = new ZonioLinkRequest
            {
                idempotencyKey = ZonioWorkshopClient.GenerateIdempotencyKey(0, "asg-" + u.unitId),
                expectedRunId = Zonio.UnitsRunId ?? "",
                operation = "create",
                kind = "home_binding",
                sourceUnitId = u.unitId,
                homeUnitId = home
            };
            // ZonioWorkshopClient.CreateLink has no homeUnitId parameter (file is not owned by WI-056): same endpoint, own POST, then let the client track the request.
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            bool posted = false;
            yield return Zonio.Client.Post<ZonioAssemblyRequestResponse>("/v0/zonio/links", JsonUtility.ToJson(req), x => { res = x; posted = true; });
            yield return WaitPosted(() => posted);
            if (res != null && res.Ok && res.Body != null && !string.IsNullOrEmpty(res.Body.requestId)) Zonio.QueryRequestStatus(res.Body.requestId);
            yield return Await(res, r);
            if (!r.Ok) yield break;
            r.UnitId = u.unitId;
            r.Succeed(u.unitId + " <- " + home + " [home.bind]");
        }

        // ---------------------------------------------------------------- request tracking

        /// <summary>Waits until the POST callback ran. A ZonioWorkshopClient method that returns early (Reality 1 off, no client) never calls back: the timeout turns that into "server neodpověděl".</summary>
        static IEnumerator WaitPosted(Func<bool> done)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!done() && Time.realtimeSinceStartup - t0 < PostTimeoutS) yield return null;
        }

        /// <summary>Turns the HTTP result of a POST into confirmed (Ok) or a reason (Fail); waits for the request to leave accepted/pending.</summary>
        IEnumerator Await(HttpResult<ZonioAssemblyRequestResponse> res, ActionResult r)
        {
            if (res == null) { r.Fail("server neodpověděl"); yield break; }
            if (!res.Ok || res.Body == null) { r.Fail(DescribeHttpError(res)); yield break; }
            var req = res.Body;
            r.Request = req;
            float t0 = Time.realtimeSinceStartup, nextPoll = t0 + PollEveryS;
            while (true)
            {
                var tracked = Zonio.GetTrackedRequest(req.requestId);
                if (tracked != null) { req = tracked; r.Request = tracked; }
                if (!string.Equals(req.status, "accepted", StringComparison.Ordinal) && !string.Equals(req.status, "pending", StringComparison.Ordinal)) break;
                float now = Time.realtimeSinceStartup;
                if (now - t0 > RequestTimeoutS) { r.Fail("požadavek " + req.requestId + " je po " + RequestTimeoutS.ToString("F0") + " s pořád " + req.status); yield break; }
                if (now >= nextPoll) { nextPoll = now + PollEveryS; Zonio.QueryRequestStatus(req.requestId); }
                yield return null;
            }
            if (string.Equals(req.status, "confirmed", StringComparison.Ordinal)) { r.Ok = true; r.Done = true; yield break; }
            r.Fail((string.IsNullOrEmpty(req.errorCode) ? req.status : req.errorCode) + (string.IsNullOrEmpty(req.message) ? "" : ": " + req.message));
        }

        /// <summary>"HTTP 501 {...&quot;error&quot;:&quot;write-upstream-readonly&quot;,&quot;message&quot;:&quot;...&quot;}" -> "write-upstream-readonly: ..." (the server's protocol error), else the raw text.</summary>
        public static string DescribeHttpError(HttpResult<ZonioAssemblyRequestResponse> res)
        {
            string raw = res.Error ?? ("HTTP " + res.Status);
            string code = JsonField(raw, "error"), msg = JsonField(raw, "message");
            if (code.Length == 0) return raw;
            string prefix = code.IndexOf("readonly", StringComparison.OrdinalIgnoreCase) >= 0 ? "read-only: " : "";
            return prefix + code + (msg.Length > 0 ? ": " + msg : "");
        }

        static string JsonField(string text, string name)
        {
            string key = "\"" + name + "\":\"";
            int at = text.IndexOf(key, StringComparison.Ordinal);
            if (at < 0) return "";
            at += key.Length;
            int end = text.IndexOf('"', at);
            while (end > 0 && text[end - 1] == '\\') end = text.IndexOf('"', end + 1);
            return end > at ? text.Substring(at, end - at) : "";
        }
    }
}
