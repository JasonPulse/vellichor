using Godot;
using Vellichor.Dat;
using Vellichor.Render;

namespace Vellichor;

/// <summary>
/// M0 render harness. Builds a lit scene with a free-look camera and renders geometry.
/// Right now it shows a PLACEHOLDER mesh so the harness is verifiable before the MMB
/// decoder lands; once decoding works, <see cref="LoadZone"/> swaps in real Ronfaure
/// meshes (corpus/ROM5/0/11.DAT) with no other change to the scene.
/// </summary>
public partial class Main : Node3D
{
    private string? _shot;
    private int _frames;
    private int _shotFrame = 10;

    // Live server bridge (VELLICHOR_ACCOUNT/PASSWORD): connects, renders live entities, then
    // does a timed graceful logout so the session is never left stale.
    private Vellichor.Net.EntityBridge? _bridge;
    private EntityRenderer? _entityRenderer;
    private EntityModelCache? _entityModels;
    private double _liveElapsed;
    private double _liveDuration = 20; // observe seconds before graceful logout (auto mode only)
    private bool _liveLoggingOut;
    private bool _liveDumped;
    private bool _autoMode; // headless VELLICHOR_AUTOLOGIN: timed observe + logout + quit
    private bool _livePlay; // VELLICHOR_LIVEPLAY: run the full play loop (HUD + control) during a timed live session
    private Vellichor.Addon.AddonLoader? _addons; // loaded Windower/Ashita addons (opt-in via VELLICHOR_ADDONS)
    private bool _quitting;          // window-close logout in progress
    private volatile bool _readyToQuit; // set by the background logout task when done

    // Zone rendering: which zone is currently built, and the node holding it (so a live zone
    // change can free + rebuild). -1 = nothing loaded yet.
    private FlyCamera? _cam;
    private Node3D? _zoneNode;
    private MeshInstance3D? _water;
    // int.MinValue = nothing loaded yet, so the first load is not treated as a zone change.
    private int _loadedZone = int.MinValue;
    private UI.LoadingScreen? _loading;
    private UI.MapScreen? _map;
    private bool _mapDemo;
    private string _corpusDir = "";
    private Vellichor.Dat.DatArchive? _dat; // FTABLE resolver for zone-id → DAT path
    private Aabb _zoneBounds;

    // Player control: the local character is driven by WorldState.X/Z (client-authoritative;
    // BuildPos broadcasts it). _localState lets movement be tested offline (no server).
    private XiHeadless.Game.WorldState? _localState;
    // A real physics body. It used to be a bare Node3D with its position assigned directly, so nothing
    // ever stopped it: the character walked through every wall in the zone. The method comments below
    // already described a CharacterBody3D with MoveAndSlide handling walls; the code just never was one.
    private CharacterBody3D? _playerBody; // ground still comes from a downward ray; walls from MoveAndSlide
    private MeshInstance3D? _playerCapsule;   // placeholder shown until the self model resolves
    private Node3D? _playerModel;             // the resolved self character model (from MyLook)
    private Skeleton3D? _playerSkel;
    private Render.AnimationDriver? _playerDriver;
    private Render.CharacterModel? _playerCharModel;
    private string? _playerClip;
    private bool _playerModelTried;
    private Label3D? _playerTag;
    private float _camYaw;
    private float _camPitch = 0.35f; // radians; positive = camera raised, looking down
    private float _camDist = 6.5f; // third-person default (was 14 — the character was a distant speck)
    private bool _orbiting;           // right-mouse held
    private float _moveSpeed = 8f;    // yalms/sec (Shift sprints)
    private bool _autoWalk;   // VELLICHOR_AUTOWALK: simulate holding W (headless movement test)
    private double _entLogAccum;
    private Vellichor.UI.GameHud? _hud;
    private Vellichor.UI.Menus.MenuManager? _menus;
    private Vellichor.UI.Menus.MenuContext? _menuCtx;

    private XiHeadless.Game.WorldState? ActiveState => _bridge?.State ?? _localState;

    public override void _Ready()
    {
        // Client settings (window size/mode) load + apply first so the window is right from frame 0,
        // and remember the size whenever the user resizes so it persists between sessions.
        Vellichor.Controls.ClientSettings.Load();
        Vellichor.Controls.ClientSettings.ApplyWindow();
        GetTree().Root.SizeChanged += Vellichor.Controls.ClientSettings.SaveWindowSize;

        // Debug: if VELLICHOR_SHOT is set, render a few frames, save a PNG, and quit.
        _shot = System.Environment.GetEnvironmentVariable("VELLICHOR_SHOT");
        _autoWalk = System.Environment.GetEnvironmentVariable("VELLICHOR_AUTOWALK") != null;
        XiHeadless.Game.PacketParsers.DebugChat = true; // log every incoming 0x017 raw (chat-reception diagnostic)
        // Position-writing is OPT-IN (safety): observe-only by default so the live character is never
        // moved/stranded by the client. AUTOWALK implies movement (it's the offline test path).
        if (int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_SHOT_FRAME"), out var sf)) _shotFrame = sf;

        // DAT texture browser: VELLICHOR_VIEW=<dat-file-or-folder> shows a thumbnail grid
        // (for inspecting/identifying mod textures) instead of loading the zone.
        string? viewPath = System.Environment.GetEnvironmentVariable("VELLICHOR_VIEW");
        if (viewPath is not null)
        {
            var layer = new CanvasLayer();
            layer.AddChild(new Vellichor.Render.DatViewer(viewPath));
            AddChild(layer);
            return;
        }

        // Ambient + sky/background. Default = a daytime procedural sky (outdoor zones read as an open world
        // and everything picks up soft skylight). VELLICHOR_NOSKY or VELLICHOR_MAGENTA fall back to a flat
        // color background (the magenta hole-diagnostic).
        bool magenta = System.Environment.GetEnvironmentVariable("VELLICHOR_MAGENTA") is not null;
        bool sky = !magenta && System.Environment.GetEnvironmentVariable("VELLICHOR_NOSKY") is null;
        var env = new Godot.Environment { TonemapMode = Godot.Environment.ToneMapper.Filmic };
        if (sky)
        {
            env.BackgroundMode = Godot.Environment.BGMode.Sky;
            env.Sky = new Sky
            {
                SkyMaterial = new ProceduralSkyMaterial
                {
                    SkyTopColor = new Color(0.35f, 0.55f, 0.85f),
                    SkyHorizonColor = new Color(0.75f, 0.80f, 0.85f),
                    GroundHorizonColor = new Color(0.70f, 0.72f, 0.72f),
                    GroundBottomColor = new Color(0.45f, 0.45f, 0.45f),
                },
            };
            env.AmbientLightSource = Godot.Environment.AmbientSource.Sky;
            env.AmbientLightEnergy = 0.7f;
        }
        else
        {
            env.BackgroundMode = Godot.Environment.BGMode.Color;
            env.BackgroundColor = magenta ? new Color(1f, 0f, 1f) : new Color(0.08f, 0.09f, 0.12f);
            env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
            env.AmbientLightColor = new Color(0.7f, 0.72f, 0.78f);
            env.AmbientLightEnergy = 1.4f;
        }
        AddChild(new WorldEnvironment { Environment = env });

        // Soft even lighting (no hard shadows) so untextured terrain reads cleanly — hard
        // self-shadowing was creating big dark patches that looked like holes.
        var sun = new DirectionalLight3D { RotationDegrees = new Vector3(-55, -40, 0), ShadowEnabled = false, LightEnergy = 0.7f };
        AddChild(sun);
        var fill = new DirectionalLight3D { RotationDegrees = new Vector3(-30, 140, 0), ShadowEnabled = false, LightEnergy = 0.4f };
        AddChild(fill);
        // The server's Vana'diel clock and weather drive these; a Vana'diel day is 57.6 real minutes, so the
        // light moves while you play.
        _sky = new Render.SkyDriver(sun, fill, env);
        AddChild(_sky);
        _loading = new UI.LoadingScreen();
        AddChild(_loading);
        _map = new UI.MapScreen();
        _map.Bind(() => ActiveState, () => _playerBody);
        AddChild(_map);

        _cam = new FlyCamera { Speed = 60f };
        AddChild(_cam);
        // Locate the FFXI install (ROM DATs): saved setting -> OS auto-detect -> repo-local dev corpus.
        // No game data is bundled; the path is resolved from the user's own retail install at runtime.
        string devCorpus = ProjectSettings.GlobalizePath("res://corpus");
        _corpusDir = Vellichor.Dat.InstallLocator.Resolve(devCorpus) ?? "";
        if (Vellichor.Dat.InstallLocator.IsValidInstall(_corpusDir))
        {
            _dat = new Vellichor.Dat.DatArchive(_corpusDir);
            GD.Print($"[install] FFXI data: {_corpusDir}");
        }
        else
        {
            GD.PrintErr("[install] No FINAL FANTASY XI installation found — prompting for its folder.");
            PromptForInstall();
        }

        // Zone-transition benchmark: VELLICHOR_ZONEBENCH="117,235,100,246,230" loads each zone in sequence
        // (the same LoadZoneById the live zone-change path uses) and times each swap — quantifies the headline
        // fast-zoning: full decode + GPU-ready build per zone, vs the retail client's multi-second stall.
        string? bench = System.Environment.GetEnvironmentVariable("VELLICHOR_ZONEBENCH");
        if (bench is not null)
        {
            var ids = new System.Collections.Generic.List<int>();
            foreach (var s in bench.Split(',')) if (int.TryParse(s.Trim(), out var z)) ids.Add(z);
            if (ids.Count == 0) ids.AddRange(new[] { 117, 235, 100, 246, 230, 103 });
            double total = 0; int n = 0;
            foreach (var z in ids)
            {
                ulong t0 = Time.GetTicksUsec();
                LoadZoneById(z);
                double ms = (Time.GetTicksUsec() - t0) / 1000.0;
                total += ms; n++;
                GD.Print($"[zonebench] zone {z} ({ZoneCatalog.NameFor(z) ?? "?"}) swapped in {ms:0.0} ms");
            }
            GD.Print($"[zonebench] {n} zones, avg {total / System.Math.Max(1, n):0.0} ms/transition (retail: multiple seconds)");
            GetTree().Quit();
            return;
        }

        GD.Print("Vellichor M0 harness up. Look: ARROW KEYS (or right-drag). Move: WASD/QE. Wheel: speed.");

        // Skinning pipeline self-test: renders a 2-bone cylinder with the top bone bent, to verify
        // Godot GPU skinning (bones/weights/skin) works before real model decode is wired in.
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_SKINTEST") != null)
        {
            var mat = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.8f, 0.3f) };
            var skel = SkinnedMeshBuilder.BuildBendTest(mat);
            AddChild(skel);
            skel.SetBonePoseRotation(1, Quaternion.FromEuler(new Vector3(0, 0, Mathf.DegToRad(55)))); // bend top
            _cam.Active = false;
            _cam.Position = new Vector3(3.5f, 1.4f, 4f);
            _cam.LookAt(new Vector3(0, 1.1f, 0), Vector3.Up);
            return;
        }

        // Animation driver self-test: bends the bend-test skeleton's top bone via an AnimationDriver
        // playing a synthetic 2-key wobble — verifies pose interpolation + application before real 0x2b
        // data is wired in. VELLICHOR_ANIM_SEEK=<seconds> jumps to a fixed time for a deterministic shot.
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_ANIMTEST") != null)
        {
            var mat = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.8f, 0.3f) };
            var skel = SkinnedMeshBuilder.BuildBendTest(mat);
            AddChild(skel);
            var driver = new Render.AnimationDriver();
            var wobble = new[]
            {
                new Render.AnimationDriver.Key(0.0f, Quaternion.FromEuler(new Vector3(0, 0, Mathf.DegToRad(-50))), null),
                new Render.AnimationDriver.Key(0.5f, Quaternion.FromEuler(new Vector3(0, 0, Mathf.DegToRad(50))), null),
                new Render.AnimationDriver.Key(1.0f, Quaternion.FromEuler(new Vector3(0, 0, Mathf.DegToRad(-50))), null),
            };
            driver.Setup(skel, new[] { new Render.AnimationDriver.Track { Bone = 1, Keys = wobble } }, numFrames: 30, fps: 30f);
            AddChild(driver);
            if (float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM_SEEK"), out var sk))
            { driver.Playing = false; driver.Seek(sk); }
            _cam.Active = false;
            _cam.Position = new Vector3(3.5f, 1.4f, 4f);
            _cam.LookAt(new Vector3(0, 1.1f, 0), Vector3.Up);
            return;
        }

        // Animated character viewer: VELLICHOR_MODELANIM=<path> builds the GPU-skinned creature and plays
        // one of its own 0x2b clips (VELLICHOR_ANIM=idl0|wlk0|run0, default first). VELLICHOR_ANIM_SEEK=<s>
        // freezes a frame for a deterministic shot; VELLICHOR_ANIM_FPS overrides playback rate.
        string? animEnv = System.Environment.GetEnvironmentVariable("VELLICHOR_MODELANIM");
        if (animEnv is not null)
        {
            string? path = int.TryParse(animEnv, out var afid)
                ? _dat?.ResolveFileId(afid)
                : System.IO.Path.Combine(_corpusDir, animEnv.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (path is null || !System.IO.File.Exists(path)) { GD.Print($"[modelanim] not found: {animEnv}"); return; }
            var bytes = System.IO.File.ReadAllBytes(path);
            var node = ModelViewer.BuildAnimatedCharacter(bytes, out var skel, out var mb, out string rep);
            if (node is null || skel is null) { GD.Print($"[modelanim] no skinned model in {animEnv}"); return; }
            AddChild(node);
            GD.Print($"[modelanim] {animEnv}: {rep}");

            // Pick a 0x2b clip by chunk name and drive it.
            string want = System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM") ?? "";
            float fps = float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM_FPS"), out var fp) ? fp : 30f;
            foreach (var c in Vellichor.Dat.ChunkReader.Walk(bytes))
            {
                if (c.Type != 0x2b) continue;
                if (want.Length > 0 && !c.Name.StartsWith(want)) continue;
                var anim = Vellichor.Dat.ModelDecoder.DecodeAnimation(bytes[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]);
                var driver = new Render.AnimationDriver();
                driver.Setup(skel, AnimationDriver.ToTracks(anim, fps), anim.NumFrames, fps);
                AddChild(driver);
                GD.Print($"[modelanim] playing '{c.Name}' bones={anim.NumBones} frames={anim.NumFrames} speed={anim.FrameSpeed:0.###}");
                if (float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM_SEEK"), out var sk))
                { driver.Playing = false; driver.Seek(sk); }
                break;
            }

            var ctr = mb.GetCenter();
            float rad = mb.Size.Length() * 0.7f + 1.5f;
            _cam.Active = false;
            _cam.Position = ctr + new Vector3(0, mb.Size.Y * 0.25f, rad);
            _cam.LookAt(ctr, Vector3.Up);
            return;
        }

        // Assembled PC viewer: VELLICHOR_PC="race[,face]" builds a humanoid from the race skeleton + face +
        // model-0 (naked) equipment via the model tables, and plays its skeleton's clip. Validates the
        // multi-DAT assembly path. race 1=HumeM 2=HumeF 3=ElvM 4=ElvF 5=TaruM 6=TaruF 7=Mithra 8=Galka.
        string? pcEnv = System.Environment.GetEnvironmentVariable("VELLICHOR_PC");
        if (pcEnv is not null)
        {
            var f = pcEnv.Split(',');
            int race = f.Length > 0 && int.TryParse(f[0], out var rr) ? rr : 1;
            int face = f.Length > 1 && int.TryParse(f[1], out var ff) ? ff : 1;
            var resolver = new ModelResolver(_corpusDir, ProjectSettings.GlobalizePath("res://data/models"));
            var look = new XiHeadless.Game.EntityLook { Known = true, Type = 1, Race = (byte)race, Face = (byte)face };
            // Optional worn equipment: VELLICHOR_PC_EQUIP="body=135,head=12,..." to render a dressed PC
            // through this reliable full-viewport path (the DatViewer SubViewport shear-distorts headless shots).
            foreach (var kv in (System.Environment.GetEnvironmentVariable("VELLICHOR_PC_EQUIP") ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries))
            {
                var ab = kv.Split('='); if (ab.Length != 2 || !int.TryParse(ab[1], out var mid)) continue;
                switch (ab[0].Trim().ToLowerInvariant())
                {
                    case "head": look.Head = (ushort)mid; break;
                    case "body": look.Body = (ushort)mid; break;
                    case "hands": look.Hands = (ushort)mid; break;
                    case "legs": look.Legs = (ushort)mid; break;
                    case "feet": look.Feet = (ushort)mid; break;
                    case "main": look.Main = (ushort)mid; break;
                    case "sub": look.Sub = (ushort)mid; break;
                    case "ranged": look.Ranged = (ushort)mid; break;
                }
            }
            if (System.Environment.GetEnvironmentVariable("VELLICHOR_MESHDIAG") is not null)
                Vellichor.Dat.ModelDecoder.VerboseDiag = true;
            // Showcase/portrait renderers (xiherald) set VELLICHOR_WEAPONS_DRAWN so weapons show in-hand (visible
            // from the front) instead of sheathed at rest (which hides them on the back/hip in a front portrait).
            Render.ModelResolver.SheatheWeapons = System.Environment.GetEnvironmentVariable("VELLICHOR_WEAPONS_DRAWN") is null;
            var recipe = resolver.PcRecipe(look);
            if (recipe is not { } r) { GD.Print($"[pc] no recipe for race {race}"); return; }
            var partBytes = new System.Collections.Generic.List<byte[]>();
            foreach (var p in r.parts) partBytes.Add(System.IO.File.ReadAllBytes(p));
            // Weapon-sheath TUNING knob: override the first forced (weapon) part's anchor bone + offset so we can
            // dial a category's sheath transform against a reference screenshot without a rebuild. Bake the found
            // values into ModelResolver once matched. VELLICHOR_WEAP_BONE=<idx> VELLICHOR_WEAP_POS="x,y,z"
            // VELLICHOR_WEAP_ROT="degX,degY,degZ" (rotation applied in the anchor bone's local frame).
            var forceOffsets = new System.Collections.Generic.List<System.Numerics.Matrix4x4>(r.forceOffsets);
            var forceBones = new System.Collections.Generic.List<int>(r.forceBones);
            if (System.Environment.GetEnvironmentVariable("VELLICHOR_WEAP_BONE") is { } wbEnv || System.Environment.GetEnvironmentVariable("VELLICHOR_WEAP_POS") is not null || System.Environment.GetEnvironmentVariable("VELLICHOR_WEAP_ROT") is not null)
            {
                int wi = forceBones.FindIndex(b => b >= 0);   // first weapon part
                if (wi >= 0)
                {
                    if (int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_WEAP_BONE"), out var wb)) forceBones[wi] = wb;
                    Vector3 P(string? s) { var f = (s ?? "").Split(','); Vector3 v = default; if (f.Length == 3) { float.TryParse(f[0], out v.X); float.TryParse(f[1], out v.Y); float.TryParse(f[2], out v.Z); } return v; }
                    var pos = P(System.Environment.GetEnvironmentVariable("VELLICHOR_WEAP_POS"));
                    var rot = P(System.Environment.GetEnvironmentVariable("VELLICHOR_WEAP_ROT"));
                    var off = System.Numerics.Matrix4x4.CreateFromYawPitchRoll(Mathf.DegToRad(rot.Y), Mathf.DegToRad(rot.X), Mathf.DegToRad(rot.Z))
                            * System.Numerics.Matrix4x4.CreateTranslation(pos.X, pos.Y, pos.Z);
                    forceOffsets[wi] = off;
                    GD.Print($"[weap-tune] part {wi} bone={forceBones[wi]} pos=({pos.X},{pos.Y},{pos.Z}) rotDeg=({rot.X},{rot.Y},{rot.Z})");
                }
            }
            var model = Render.CharacterModel.DecodeAssembled(System.IO.File.ReadAllBytes(r.skeleton), partBytes, null, forceBones, forceOffsets);
            if (model is null) { GD.Print("[pc] assembly failed"); return; }
            if (System.Environment.GetEnvironmentVariable("VELLICHOR_MESHDIAG") is not null)
                GD.Print("[meshdiag]" + Vellichor.Dat.ModelDecoder.MeshDiag);
            var (root, skel, mb2) = model.BuildInstance();
            AddChild(root);
            GD.Print($"[pc] race {race} face {face}: parts={r.parts.Count} bones={model.BoneCount} clips=[{string.Join(",", model.ClipNames)}]");
            if (System.Environment.GetEnvironmentVariable("VELLICHOR_BONEPOS") is not null)
                for (int bi = 0; bi < skel.GetBoneCount(); bi++)
                {
                    var o = skel.GetBoneGlobalRest(bi).Origin;
                    GD.Print($"  bone {bi,3} parent={skel.GetBoneParent(bi),3} rest=({o.X:0.00},{o.Y:0.00},{o.Z:0.00})");
                }
            string want = System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM") ?? "";
            var clipName = want.Length > 0 ? model.FindClip(want) : model.FindClip("idl", "wlk", "");
            if (clipName is not null && model.Clip(clipName) is { } cc)
            {
                var driver = new Render.AnimationDriver(); AddChild(driver);
                if (System.Environment.GetEnvironmentVariable("VELLICHOR_ADDITIVE") is { } addEnv)
                    driver.Additive = addEnv is "1" or "true";

                // FFXI splits each motion into a lower-body ("...0") + upper-body ("...1") clip that play
                // together. Base = the lower half (or VELLICHOR_ANIM_BASE, e.g. walk-legs under a cast); the
                // upper half (or VELLICHOR_ANIM_UPPER) is overlaid so the WHOLE body animates, not just half.
                var (lo, up) = model.MotionHalves(clipName);
                string baseWant = System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM_BASE") ?? "";
                string? baseClip = baseWant.Length > 0 ? model.FindClip(baseWant) : (lo ?? clipName);
                string upWant = System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM_UPPER") ?? "";
                string? upClip = upWant.Length > 0 ? model.FindClip(upWant) : up;

                var bc = baseClip is not null ? model.Clip(baseClip) : cc;
                var b = bc ?? cc;
                driver.Setup(skel, b.tracks, b.frames, b.fps);
                string overlayInfo = "(none)";
                if (upClip is not null && upClip != baseClip && model.Clip(upClip) is { } uc)
                { driver.SetOverlay(uc.tracks, uc.frames, uc.fps); overlayInfo = $"{upClip} tracks={uc.tracks.Length}"; }

                if (float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_ANIM_SEEK"), out var sk2))
                { driver.Playing = false; driver.Seek(sk2); }
                GD.Print($"[pc] playing base '{baseClip}' fps={b.fps:0.00} frames={b.frames} tracks={b.tracks.Length} + upper {overlayInfo}");
            }
            // Robust framing: BuildInstance's reported bounds under-report skinned meshes, so walk the actual
            // MeshInstance3D descendants and merge their world-space AABBs.
            Aabb wa = default; bool hasA = false;
            var st = new System.Collections.Generic.Stack<Node>(); st.Push(root);
            while (st.Count > 0) { var nd = st.Pop(); foreach (var ch in nd.GetChildren()) st.Push(ch);
                if (nd is MeshInstance3D mi && mi.Mesh is not null) { var gb = mi.GlobalTransform * mi.GetAabb(); if (!hasA) { wa = gb; hasA = true; } else wa = wa.Merge(gb); } }
            var ctr = hasA ? wa.GetCenter() : mb2.GetCenter();
            // Use the full diagonal (not just height) so an outstretched-arm reference pose still fits the frame.
            float rad = (hasA ? wa.Size.Length() : mb2.Size.Length()) * 0.85f + 1.5f;
            if (float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_PC_ZOOM"), out var zf) && zf > 0f) rad /= zf;
            // VELLICHOR_PC_CAM=deg orbits the camera around Y (0=+Z side, 90=+X, 180=-Z, 270=-X) so we can
            // inspect left/right completeness — a side profile hides a missing lateral half.
            float camDeg = float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_PC_CAM"), out var cd) ? cd : 270f; // default: FORWARD-facing (character looks at camera)
            float ca = Mathf.DegToRad(camDeg);
            _cam.Active = false; _cam.Position = ctr + new Vector3(Mathf.Sin(ca) * rad, 0, Mathf.Cos(ca) * rad); _cam.LookAt(ctr, Vector3.Up);
            return;
        }

        // Effect viewer: VELLICHOR_EFFECT=<fileId or ROM/dir/file.DAT> decodes a spell/ability effect DAT
        // and plays it (real 0x20 sprites as additive particle generators) at the origin.
        string? fxEnv = System.Environment.GetEnvironmentVariable("VELLICHOR_EFFECT");
        if (fxEnv is not null)
        {
            string? path = int.TryParse(fxEnv, out var ffid)
                ? _dat?.ResolveFileId(ffid)
                : System.IO.Path.Combine(_corpusDir, fxEnv.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (path is null || !System.IO.File.Exists(path)) { GD.Print($"[effect] not found: {fxEnv}"); return; }
            var eff = Vellichor.Dat.EffectDecoder.Decode(System.IO.File.ReadAllBytes(path));
            GD.Print($"[effect] {fxEnv}: {eff.Diag}");
            float efScale = float.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_EFFECT_SCALE"), out var es) ? es : 1f;
            var fxNode = Render.EffectPlayer.Build(eff, efScale);
            AddChild(fxNode);
            _cam.Active = false;
            _cam.Position = new Vector3(0, 1.2f, 4.5f);
            _cam.LookAt(new Vector3(0, 0.8f, 0), Vector3.Up);
            return;
        }

        // Standalone model viewer: VELLICHOR_MODEL=<fileId or ROM/dir/file.DAT> renders one model DAT
        // (MMB geometry + IMG textures) centered at origin — for inspecting creature/NPC/object models.
        string? modelEnv = System.Environment.GetEnvironmentVariable("VELLICHOR_MODEL");
        if (modelEnv is not null)
        {
            string? path = int.TryParse(modelEnv, out var fid)
                ? _dat?.ResolveFileId(fid)
                : System.IO.Path.Combine(_corpusDir, modelEnv.Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (path is null || !System.IO.File.Exists(path)) { GD.Print($"[model] not found: {modelEnv}"); return; }
            var bytes = System.IO.File.ReadAllBytes(path);
            Aabb mb;
            // Character/NPC skinned model (0x29 skeleton + 0x2a meshes) first; else MMB object; else skeleton gizmo.
            var charNode = ModelViewer.BuildCharacter(bytes, out mb, out string crep);
            if (charNode is not null) { AddChild(charNode); GD.Print($"[model] {modelEnv}: {crep}"); }
            else
            {
                var node = ModelViewer.Build(bytes, out mb, out string mrep);
                AddChild(node);
                GD.Print($"[model] {modelEnv} -> {path[(_corpusDir.Length + 1)..]}: {mrep}");
                var skelNode = ModelViewer.BuildSkeleton(bytes, out Aabb sb, out string srep);
                if (skelNode is not null) { AddChild(skelNode); GD.Print($"[model] {srep}"); if (mb.Size.Length() < 0.1f) mb = sb; }
            }
            var ctr = mb.GetCenter();
            float rad = mb.Size.Length() * 0.7f + 1.5f;
            _cam.Active = false;
            _cam.Position = ctr + new Vector3(0, mb.Size.Y * 0.25f, rad);
            _cam.LookAt(ctr, Vector3.Up);
            return;
        }

        // Model gallery: VELLICHOR_GALLERY=<ROMdir rel path> tiles every model DAT (MMB, no MZB) in a
        // grid, each scaled to a cell — validates the model decoder broadly + surfaces creatures.
        string? galEnv = System.Environment.GetEnvironmentVariable("VELLICHOR_GALLERY");
        if (galEnv is not null)
        {
            var dir = System.IO.Path.Combine(_corpusDir, galEnv.Replace('/', System.IO.Path.DirectorySeparatorChar));
            const int cols = 6, maxN = 30; const float cell = 5f;
            int placed = 0;
            foreach (var f in System.IO.Directory.GetFiles(dir, "*.DAT"))
            {
                byte[] bytes; try { bytes = System.IO.File.ReadAllBytes(f); } catch { continue; }
                var ch = Vellichor.Dat.ChunkReader.Walk(bytes);
                if (!Vellichor.Dat.ChunkReader.LooksChunked(bytes)) continue;
                bool hasMmb = false, hasMzb = false;
                foreach (var c in ch) { if (c.Type == 0x2e) hasMmb = true; if (c.Type == 0x1c) hasMzb = true; }
                if (!hasMmb || hasMzb) continue;
                Node3D node; Aabb mb;
                try { node = ModelViewer.Build(bytes, out mb, out _); } catch { continue; }
                if (mb.Size.Length() < 0.01f) { node.QueueFree(); continue; }
                float sc = 3.2f / Mathf.Max(mb.Size.Length(), 0.01f);
                node.Scale = Vector3.One * sc;
                node.Position = -mb.GetCenter() * sc + new Vector3(0, mb.Size.Y * sc * 0.5f, 0);
                int col = placed % cols, r = placed / cols;
                var slot = new Node3D { Position = new Vector3(col * cell, 0, r * cell) };
                slot.AddChild(node);
                AddChild(slot);
                if (++placed >= maxN) break;
            }
            GD.Print($"[gallery] {galEnv}: {placed} models");
            int rows = (placed + cols - 1) / cols;
            var mid = new Vector3((cols - 1) * cell / 2, 0, (rows - 1) * cell / 2);
            _cam.Active = false;
            _cam.Position = mid + new Vector3(0, cols * cell * 0.5f, rows * cell * 0.9f + 6);
            _cam.LookAt(mid, Vector3.Up);
            return;
        }

        // Particle effect test: VELLICHOR_FXTEST renders a fire + smoke plume (GPU billboards).
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_FXTEST") != null)
        {
            var fire = EffectFx.Fire(); fire.Preprocess = 1.0; fire.Position = new Vector3(-1.1f, 0, 0); AddChild(fire);
            var smoke = EffectFx.Smoke(); smoke.Preprocess = 2.0; smoke.Position = new Vector3(1.1f, 0.2f, 0); AddChild(smoke);
            _cam.Active = false;
            _cam.Position = new Vector3(0, 1.6f, 5.5f);
            _cam.LookAt(new Vector3(0, 1.3f, 0), Vector3.Up);
            _shotFrame = System.Math.Max(_shotFrame, 30); // let the particle sim populate before the shot
            return;
        }

        // ---- mode selection -------------------------------------------------------------------
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_HOOKTEST") == "1") HookSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_LUATEST") == "1") LuaSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_ADDONTEST") == "1") AddonSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_LOADERTEST") == "1") LoaderSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_LUARACE") == "1") LuaRaceSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_LINKTEST") == "1") LinkSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_DMSGTEST") == "1") DMsgSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_DMSGMAP") is { Length: > 0 } dmm) DMsgZoneMap(dmm);
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_DIALOGTEST") == "1") ZoneDialogSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_EVTFIELDS") == "1") EventFieldSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_PCFIELDS") == "1") PcFieldSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_AXISTEST") == "1") AxisSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_LIGHTTEST") is { Length: > 0 } lt) ZoneLightSelfTest(lt);
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_IMGDUMP") is { Length: > 0 } imd) ImgDump(imd);
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_BUFFTEST") is { Length: > 0 } bft) BuffIconSelfTest(bft);
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_EVENTTEST") == "1") AddonEventSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_ACTTEST") == "1") ActionParseSelfTest();
        _hotbarTest = System.Environment.GetEnvironmentVariable("VELLICHOR_HOTBARTEST") == "1";
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_NORMTEST") is { Length: > 0 } nt) NormalSelfTest(nt);
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_GSPROBE") is { Length: > 0 } gsp) GearSwapProbe(gsp);
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_ASHPROBE") is { Length: > 0 } ash) AshitaProbe(ash);
        if (double.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_PERF"), out var pf)) _perfFor = pf;
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_ATTEST") == "1")
        {
            Vellichor.Net.AutoTranslate.Load(ProjectSettings.GlobalizePath("res://data"));
            GD.Print($"[attest] {Vellichor.Net.AutoTranslate.Count} phrases loaded");
            GD.Print($"[attest] {Vellichor.Net.AutoTranslate.SelfTest()}");
            GD.Print("[attest] DONE");
        }
        _walkTest = System.Environment.GetEnvironmentVariable("VELLICHOR_WALKTEST") == "1";
        _swingTest = System.Environment.GetEnvironmentVariable("VELLICHOR_SWINGTEST") == "1";
        _skyTest = System.Environment.GetEnvironmentVariable("VELLICHOR_SKYTEST") == "1";
        _mapDemo = System.Environment.GetEnvironmentVariable("VELLICHOR_MAP") == "1";
        _zoneTest = System.Environment.GetEnvironmentVariable("VELLICHOR_ZONETEST") == "1";
        _npcTest = System.Environment.GetEnvironmentVariable("VELLICHOR_NPCTEST") == "1";
        _fxTest = System.Environment.GetEnvironmentVariable("VELLICHOR_SPELLFX") == "1";
        _totTest = System.Environment.GetEnvironmentVariable("VELLICHOR_TOTTEST") == "1";
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_SEARCHTEST") == "1") SearchSelfTest();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_HUDMOVE") == "1")
        { Vellichor.Controls.HudLayout.Load(); Vellichor.Controls.HudLayout.SetOffset("stats", new Vector2(360, -120)); Vellichor.Controls.HudLayout.SetScale("stats", 1.4f); Vellichor.Controls.HudLayout.SetAlpha("party", 0.35f); } // persist test: stats moved+scaled, party faded
        // OFFLINE diagnostics (no server): VELLICHOR_ZONE=<id>, VELLICHOR_PLAYER_AT, VELLICHOR_ENT_DEMO.
        // LIVE: the login/char-select UI drives the connection; VELLICHOR_AUTOLOGIN skips the UI and
        // auto-connects (headless testing) with a timed graceful logout.
        string? acct = System.Environment.GetEnvironmentVariable("VELLICHOR_ACCOUNT");
        bool entDemo = System.Environment.GetEnvironmentVariable("VELLICHOR_ENT_DEMO") != null;
        bool forceZoneSet = int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_ZONE"), out var forceZone);
        bool playerAtSet = System.Environment.GetEnvironmentVariable("VELLICHOR_PLAYER_AT") != null;
        bool offline = forceZoneSet || entDemo || playerAtSet;

        const string host = SearchHost, clientVer = "30251101_2";
        string resDir = ProjectSettings.GlobalizePath("res://res");

        if (offline)
        {
            _entityRenderer = new EntityRenderer();
            AttachModels(_entityRenderer);
            AddChild(_entityRenderer);
            LoadZoneById(forceZoneSet ? forceZone : ZoneCatalog.DefaultZoneId);
        }
        else
        {
            // Live: renderer + bridge; the server-reported zone id drives geometry (see _Process).
            _entityRenderer = new EntityRenderer();
            AttachModels(_entityRenderer);
            AddChild(_entityRenderer);
            _bridge = new Vellichor.Net.EntityBridge();
            if (double.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_LIVE_SECS"), out var s)) _liveDuration = s;

            if (System.Environment.GetEnvironmentVariable("VELLICHOR_AUTOLOGIN") != null && acct is not null)
            {
                _autoMode = true; // timed observe + graceful logout + quit (headless test path)
                _livePlay = System.Environment.GetEnvironmentVariable("VELLICHOR_LIVEPLAY") != null; // also build HUD + run play loop
                string pass = System.Environment.GetEnvironmentVariable("VELLICHOR_PASSWORD") ?? "";
                int attempts = int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_LIVE_ATTEMPTS"), out var a) ? a : 1;
                GD.Print($"[live] auto-login as '{acct}' (no UI; select-existing, no create; attempts={attempts})");
                _ = System.Threading.Tasks.Task.Run(() =>
                    _bridge.ConnectAsync(host, clientVer, acct, pass, resDir, attempts));
            }
            else
            {
                // Interactive login/character-select UI. Intercept window-close AND terminal signals
                // (Ctrl+C/SIGTERM/SIGHUP) so ANY exit runs the graceful logout then a clean SIGKILL.
                GetTree().AutoAcceptQuit = false;
                RegisterSignals();
                var ui = new Vellichor.UI.ClientUi(_bridge, host, clientVer, resDir);
                ui.EnteredWorld += () => GD.Print("[live] entered world — rendering the server-reported zone");
                AddChild(ui);
            }
        }

        // (ENT_DEMO entities are injected into the persistent _localState below so they render every frame.)

        // Offline movement harness: VELLICHOR_PLAYER_AT="x,y,z" (FFXI coords) drops a controllable
        // local player there — WASD works exactly like live, but nothing is sent to a server. Used
        // to iterate on movement/camera over real terrain without a connection.
        string? at = System.Environment.GetEnvironmentVariable("VELLICHOR_PLAYER_AT");
        if (at is not null && _zoneNode is not null)
        {
            if (_entityRenderer is null) { _entityRenderer = new EntityRenderer(); AttachModels(_entityRenderer); AddChild(_entityRenderer); }
            var xyz = at.Split(',');
            if (xyz.Length == 3
                && float.TryParse(xyz[0], out var fx) && float.TryParse(xyz[1], out var fy) && float.TryParse(xyz[2], out var fz))
            {
                // MyId matches the self entity below. Left at 0 it collided with the demo combat events,
                // which carry actor 0 too, so the player read every demo damage number as its own swing and
                // held an attack clip that blocked locomotion (the walk check saw 'at00' on its first leg).
                _localState = new XiHeadless.Game.WorldState { MyId = 38, MyName = "Zenku", X = fx, Y = fy, Z = fz, ZoneId = (ushort)(_loadedZone > 0 ? _loadedZone : 0) };
                _localState.Entities[38] = new XiHeadless.Game.Entity
                { Id = 38, Index = 0x400, Name = "Zenku", X = fx, Y = fy, Z = fz, Allegiance = 1, TypeKnown = true };
                // Sample stats + chat so the HUD is self-verifiable offline (screenshot).
                _localState.MaxHp = 1109; _localState.Hp = 940; _localState.MaxMp = 10; _localState.Mp = 10;
                // Hpp is the percentage the server sends separately; leaving it 0 made the offline demo
                // look dead to anything that keys off HP (the death menu, the corpse pose).
                _localState.Hpp = (byte)(_localState.Hp * 100 / _localState.MaxHp);
                _localState.Tp = 1250; _localState.MainJob = 21; _localState.MainJobLevel = 73; _localState.SubJob = 22; _localState.Gil = 29963;
                _localState.ExpNow = 4200; _localState.ExpNext = 10000; // so the HUD exp bar shows offline
                // Offline self-model harness: give ourselves a real look + a model cache so the self renders as
                // a proper character (not a capsule) — lets facing / walk animation be validated offline (AUTOWALK).
                _localState.MyLook = new XiHeadless.Game.EntityLook { Type = 1, Race = 7, Face = 1, Known = true, Head = 1, Body = 5, Hands = 3, Legs = 2, Feet = 4, Main = 66 };
                _localState.Skills[4] = 269; // GreatSword skill points, so the Weapon Skills menu populates offline
                _localState.AbilityUsedMs[(XiHeadless.Game.Ability)343] = System.Environment.TickCount64; // Bolster on cooldown (client-clock recast)
                _localState.AbilityRecast[243] = (57, System.Environment.TickCount64); // Full Circle on server recast (0x119 path)
                if (_dat is not null) _entityModels ??= new EntityModelCache(_dat, _corpusDir, ProjectSettings.GlobalizePath("res://data/models"));
                EnsureMenus();
                // Demo inventory + a few known spells so the menu system is screenshot-verifiable offline.
                void Inv(byte slot, ushort id, ushort qty) { _localState.Inventory[((byte)0, slot)] = id; _localState.InventoryQty[((byte)0, slot)] = qty; }
                Inv(1, 4096, 12); Inv(2, 4112, 8); Inv(3, 4128, 3); Inv(4, 4148, 5); Inv(5, 16535, 1); Inv(6, 643, 4); Inv(7, 4300, 2);
                // Demo equipped gear + spare pieces so the Equipment menu shows real items and the gear-swap
                // picker has candidates offline (real item ids so names/slot masks resolve).
                void Equip(byte eslot, byte islot, ushort id) { Inv(islot, id, 1); _localState.EquippedFrom[eslot] = (0, islot); }
                Equip(0, 20, 16385); Equip(4, 21, 10384); Equip(5, 22, 10240);
                Equip(6, 23, 10300); Equip(7, 24, 10326); Equip(8, 25, 10350);
                Inv(30, 10241, 1); Inv(31, 10242, 1); // spare body pieces to swap into slot 5
                // A few items in the Mog Satchel (container 5) so the Other bags picker has content offline.
                void Bag(byte container, byte slot, ushort id, ushort qty)
                { _localState.Inventory[(container, slot)] = id; _localState.InventoryQty[(container, slot)] = qty; }
                Bag(5, 1, 4096, 12); Bag(5, 2, 4148, 3); Bag(5, 3, 16535, 1);
                _localState.KnownSpellBits = new byte[160];
                foreach (ushort sid in new ushort[] { 1, 2, 3, 7, 25, 40, 108, 320 })
                    _localState.KnownSpellBits[sid >> 3] |= (byte)(1 << (sid & 7));
                string? demoMenu = System.Environment.GetEnvironmentVariable("VELLICHOR_MENU");
                if (demoMenu is not null) Callable.From(() => OpenDemoMenu(demoMenu)).CallDeferred();
                _localState.AddChat(6, "Oston", "Hello there, adventurer!", 0);
                _localState.AddChat(1, "Vaughnn", "{Seeking party} Tahrongi Canyon, need healer!", 0);
                _localState.AddChat(4, "Lola", "on my way to camp", 0);
                _localState.AddChat(3, "Zeke", "you around later?", 0);
                _localState.AddChat(0, "", "Obtained 320 gil.", 0);
                // demo entities near the player (entity frame: X=self.X, vertical=self.Z(fz), horizZ=self.Y(fy)),
                // each given a REAL look so the resolver/model pipeline renders actual FFXI models in-world:
                // assembled PCs of several races + a self-contained creature (via the creature-band file id).
                var looks = new XiHeadless.Game.EntityLook[]
                {
                    new() { Known = true, Type = 1, Race = 1, Face = 1 }, // Hume male
                    new() { Known = true, Type = 0, ModelId = 236 },      // creature (52795+236 = ROM9/2/8)
                    new() { Known = true, Type = 1, Race = 4, Face = 1 }, // Elvaan female
                    new() { Known = true, Type = 1, Race = 8, Face = 1 }, // Galka
                    new() { Known = true, Type = 1, Race = 7, Face = 1 }, // Mithra
                    default,                                              // no look -> capsule
                };
                var names = new[] { "Hume", "Beast", "Elvaan", "Galka", "Mithra", "Capsule" };
                var hps = new byte[] { 55, 30, 80, 100, 15, 0 };
                for (int k = 0; k < 6; k++)
                    _localState.Entities[(uint)(200 + k)] = new XiHeadless.Game.Entity
                    // Y is the vertical and Z the horizontal for entities AND for the self, so the demo
                    // crowd takes the player's own fy/fz straight across. This used to read (Y = fz, Z = fy)
                    // to compensate for the self parser storing those two the other way round, which is no
                    // longer true and left the demo crowd floating off the ground.
                    { Id = (uint)(200 + k), Name = names[k], X = fx + (k - 2) * 2.2f, Y = fy, Z = fz + 5,
                      Allegiance = (byte)(k % 4), TypeKnown = true, Look = looks[k], Hpp = hps[k] };
                // Demo floating combat text (damage/heal/miss) so the feedback pipeline is self-verifiable offline.
                _localState.AddCombatFx(200, 128, 0, 0);   // damage on the Hume
                _localState.AddCombatFx(201, 512, 0, 0);   // big damage on the creature
                _localState.AddCombatFx(202, 240, 1, 0);   // heal on the Elvaan
                _localState.AddCombatFx(203, 0, 2, 0);     // miss on the Galka
                // Demo party (self + 2 in-zone members named via entities + 1 out-of-zone) so the party window
                // is self-verifiable offline.
                // Names and jobs come off the party packets themselves, so the demo carries them too: the
                // out-of-zone member is the case that used to read "Member 3E7" with no job at all.
                _localState.PartyMembers[200] = new XiHeadless.Game.PartyMember
                { Id = 200, Hpp = 88, Mpp = 40, Zone = 0, Name = "Vaughnn", MainJob = 1, MainJobLevel = 75, SubJob = 13, SubJobLevel = 37 };
                foreach (var (pslot, pfx) in new[] { (0, 40), (1, 33), (2, 6) })   // Protect, Haste, Silence
                    _localState.PartyMembers[200].StatusIcons[pslot] = (ushort)pfx;
                for (int i = 3; i < 32; i++) _localState.PartyMembers[200].StatusIcons[i] = 255;
                _localState.PartyMembers[202] = new XiHeadless.Game.PartyMember
                { Id = 202, Hpp = 55, Mpp = 100, Zone = 0, Name = "Lola", MainJob = 3, MainJobLevel = 73, SubJob = 5, SubJobLevel = 36 };
                _localState.GuildOpenState = 0;
                _localState.GuildSells.Add((4096, 8, 12, 240));
                _localState.GuildSells.Add((4128, 0, 6, 1800));
                _localState.GuildBuys.Add((4181, 3, 10, 95));
                _localState.Alliance.Add(new XiHeadless.Game.AllianceSlot(200, 0x11, 0, true, true, 0));
                _localState.Sparks = 45200; _localState.Deeds = 12;
                _localState.PartyMembers[999] = new XiHeadless.Game.PartyMember
                { Id = 999, Hpp = 0, Mpp = 0, Zone = 234, Name = "Zeke", MainJob = 8, MainJobLevel = 71, SubJob = 1, SubJobLevel = 35 };
                // Demo status effects so the buff strip + Effects menu render offline: Protect, Shell, Haste, Refresh, Food.
                _localState.StatusIcons[0] = 40; _localState.StatusIcons[1] = 41; _localState.StatusIcons[2] = 33;
                _localState.StatusIcons[3] = 43; _localState.StatusIcons[4] = 251;
                for (int si = 5; si < _localState.StatusIcons.Length; si++) _localState.StatusIcons[si] = 255;
                // The demo bag now carries what the server would have said: a real capacity and a finished
                // listing, so the menu shows "n/80" rather than a bare count and "(empty)" rather than a hedge.
                _localState.BagMax[0] = 80;
                _localState.InventoryReady = true;
                foreach (var (rid, rc) in new[] { (2, 1), (11, 0), (130, 47) }) _localState.RoeActive[rid] = rc;
                _localState.JobEmotes = 0b1000_0000_0101;   // WAR, WHM, RDM and GEO unlocked
                // The first demo entity is named "Hume"; give it an inspect line and target it so the
                // readout can be captured.
                _localState.InspectMessages["Hume"] = ("Selling Kraken Club, /tell me", true);
                if (System.Environment.GetEnvironmentVariable("VELLICHOR_INSPECTDEMO") == "1")
                    _localState.CurrentTargetId = 200;
                _localState.ChairEmotes = 0b11;
                // A treasure pool mid-lot, so the screen can be captured without a party kill.
                _localState.Pool[0] = (4096, 1, 0x1234, 812, 812, "Zenku");
                _localState.Pool[1] = (4181, 2, 0x1234, -1, 640, "Vaughnn");
                _localState.Pool[3] = (4128, 1, 0x1234, -2, -1, "");
                // A few real currencies so the screen can be captured without a live character.
                foreach (var (cn, cv) in new (string, long)[]
                         { ("conquest_points_sandoria", 41300), ("beastmans_seals_stored", 87),
                           ("bayld", 99999), ("cruor", 12840) })
                    _localState.Currencies[cn] = cv;
                _localState.LinkshellMessage[0] = "Dynamis Thursday 8pm, sky Sunday. Sign up in the forum.";
                _localState.LinkshellName[0] = "Nightfall";
                _localState.EquippedLinkshellNum = 1; _localState.EquippedLinkshellSlot = 9;
                // A couple of parcels so the mailbox can be captured without a live delivery box.
                _localState.DboxIn[0] = (4096, 3, "Vaughnn", 0x07);
                _localState.DboxIn[2] = (4181, 1, "Lola", 0x07);
                // A handful of real key item ids so the menu can be captured without a live character.
                _localState.KeyItemHeld[0] = new byte[64];
                _localState.KeyItemSeen[0] = new byte[64];
                foreach (int ki in new[] { 1, 2, 5, 28, 128, 200 })
                {
                    _localState.KeyItemHeld[0][ki >> 3] |= (byte)(1 << (ki & 7));
                    if (ki % 2 == 0) _localState.KeyItemSeen[0][ki >> 3] |= (byte)(1 << (ki & 7));
                }
                // VELLICHOR_TRADEDEMO=1 stages an open trade window so the prompt and the item action can
                // be captured without a second player.
                if (System.Environment.GetEnvironmentVariable("VELLICHOR_TRADEDEMO") == "1")
                {
                    _localState.TradeOpen = true;
                    _localState.TradePartnerId = 200;
                    _localState.TradeTheirs[0] = (4096, 1);
                    _localState.TradeTheirs[1] = (4128, 3);
                    _localState.TradeMine[0] = (4181, 12);
                }
                // VELLICHOR_EVENTDEMO=<id> puts the offline state in an event so the option prompt can be
                // captured without a live NPC.
                if (ushort.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_EVENTDEMO"), out var demoEv))
                { _localState.EventActive = true; _localState.EventId = demoEv; }
                // VELLICHOR_BUFFTEST replaces the demo's five effects with the requested list, so a
                // screenshot run shows exactly the effects being checked.
                if (_buffTestIds is not null)
                {
                    long vn = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - XiHeadless.Game.WorldState.VanadielEpochUnix;
                    for (int si = 0; si < _localState.StatusIcons.Length; si++)
                    {
                        _localState.StatusIcons[si] = si < _buffTestIds.Count ? _buffTestIds[si] : (ushort)255;
                        // Staggered demo durations so a capture shows seconds, minutes and hours side by
                        // side, plus one untimed effect, which is what a real bar looks like.
                        _localState.StatusExpiry[si] = si >= _buffTestIds.Count ? 0
                            : si % 4 == 3 ? 0x7FFFFFFF
                            : unchecked((uint)((vn + 45 + si * 700) * 60));
                    }
                }
                // Demo shop (only when previewing the shop menu, so it doesn't auto-pop over other HUD demos).
                if (demoMenu == "shop")
                {
                    _localState.Shop[0] = (4096, 8); _localState.Shop[1] = (4112, 12); _localState.Shop[2] = (4128, 40);
                    _localState.Shop[3] = (4148, 60); _localState.Shop[4] = (16448, 500); _localState.Shop[5] = (643, 120);
                }
                // Demo follow / auto-run: a dummy target 25y north; log the closing distance to prove movement.
                if (demoMenu is "follow" or "autorun")
                {
                    _localState.Entities[4321] = new XiHeadless.Game.Entity
                    { Id = 4321, Index = 300, Name = "FollowDummy", X = 0, Y = 0, Z = 25, Hpp = 100, Allegiance = 1, TypeKnown = true };
                    if (demoMenu == "follow") { _localState.CurrentTargetId = 4321; _followId = 4321; }
                    else _autoRun = true;
                    for (int t = 1; t <= 3; t++)
                    {
                        int tt = t;
                        GetTree().CreateTimer(tt * 0.9).Timeout += () =>
                        {
                            var b = _playerBody; if (b is null) return;
                            float xz = ((new Vector3(0, 0, 25) - b.Position) with { Y = 0 }).Length();
                            GD.Print($"[verify {demoMenu}] t={tt * 0.9:0.0}s playerZ={b.Position.Z:0.0} distToTarget={xz:0.0}");
                        };
                    }
                }
                // Demo sell-confirm prompt (an appraisal reply already arrived): 12 of item 4096 at 8g each.
                if (demoMenu == "bazaar")
                {
                    _localState.BazaarList[0] = (4096, 120, 12);
                    _localState.BazaarList[1] = (16535, 8500, 1);
                    _localState.BazaarList[2] = (643, 45, 4);
                }
                if (demoMenu == "search")
                {
                    // Real rows captured from a live /sea all against the server, so the layout is verified
                    // against actual data rather than invented names.
                    _searchResults.Add(new Vellichor.Net.SearchResult("Raedra", 100, 0, 1, 2, 28, 14, 1, 3, 0, 63, 0, 0));
                    _searchResults.Add(new Vellichor.Net.SearchResult("Shenfar", 109, 1, 19, 1, 24, 12, 3, 1, 0, 61, 0, 0));
                    _searchResults.Add(new Vellichor.Net.SearchResult("Siagren", 120, 2, 7, 1, 33, 16, 7, 2, 0, 68, 0, 0));
                    _searchResults.Add(new Vellichor.Net.SearchResult("Zzshekashi", 241, 0, 3, 4, 28, 14, 6, 1, 0, 32, 0, 0));
                    _searchStatus = "4 found";
                }
                // Live capture: pull a real auction category and its sale history off the search server
                // before the menu opens, so the screenshot shows the server's own data.
                if (demoMenu is "ahcat" or "ahitem")
                {
                    try
                    {
                        var c = new Vellichor.Net.SearchClient(SearchHost);
                        _ahItems.AddRange(c.AuctionBrowse(38));
                        _ahStatus = $"{_ahItems.Count} item(s)";
                        if (demoMenu == "ahitem" && _ahItems.Count > 0)
                        {
                            _ahSales.AddRange(c.AuctionHistory(643, false)); // Iron Ore
                            _ahStatus = $"{_ahSales.Count} sale(s)";
                        }
                    }
                    catch (System.Exception e) { GD.Print($"[ah] live capture failed: {e.Message}"); }
                }
                if (demoMenu is "settings" or "settingsearch" or "settingscat")
                {
                    // In-memory only: a demo must never leave its seed values in the player's real config.
                    Vellichor.Controls.ClientSettings.Transient = true;
                    Vellichor.Controls.ClientSettings.Set("ui.font_size", "16");
                    Vellichor.Controls.ClientSettings.Set("chat.filter.party", "1");
                }
                if (demoMenu == "gathering")
                {
                    _localState.FishOnLine = true;
                    _localState.FishGame = (180, 4, 3, 6, 25, 2, 45, 1, 0);
                    _localState.Inventory[(0, 30)] = 605;   // Pickaxe
                    _localState.Inventory[(0, 31)] = 1020;  // Hatchet
                }
                if (demoMenu is "conquest" or "worldmap" or "worldregion")
                {
                    _localState.ConquestKnown = true;
                    _localState.ConquestPoints = 14350;
                    _localState.ConquestNextTally = 3;
                    _localState.ConquestSandoriaPct = 41; _localState.ConquestBastokPct = 35; _localState.ConquestWindurstPct = 24;
                    _localState.ImperialStanding = 2100;
                    // Owner ids: 0 San d'Oria, 1 Bastok, 2 Windurst, 3 beastmen.
                    _localState.ConquestRegions[0] = (88, 80, 1, 0);   // Ronfaure
                    _localState.ConquestRegions[3] = (74, 70, 1, 1);   // Gustaberg
                    _localState.ConquestRegions[5] = (69, 62, 1, 2);   // Sarutabaruta
                    _localState.ConquestRegions[8] = (40, 12, 2, 3);   // Fauregandi
                    _localState.ConquestRegions[2] = (55, 51, 1, 0);   // Norvallen
                    _localState.ConquestRegions[7] = (33, 29, 2, 1);   // Aragoneu
                }
                if (demoMenu is "synth" or "synthmat")
                {
                    // A wind crystal plus real craft materials, at real inventory slots.
                    _localState.Inventory[(0, 12)] = 4098; _localState.InventoryQty[(0, 12)] = 6;  // Wind Crystal
                    _localState.Inventory[(0, 20)] = 640;  _localState.InventoryQty[(0, 20)] = 4;  // Copper Ore
                    _localState.Inventory[(0, 21)] = 643;  _localState.InventoryQty[(0, 21)] = 2;  // Iron Ore
                    _localState.Inventory[(0, 22)] = 762;  _localState.InventoryQty[(0, 22)] = 1;  // Grass Thread
                }
                if (demoMenu == "mounts")
                {
                    // Chocobo (0), Raptor (2), Tiger (3), Fenrir (10), Moogle (12), Byakko (33).
                    foreach (int m in new[] { 0, 2, 3, 10, 12, 33 })
                        _localState.MountBits[m >> 3] |= (byte)(1 << (m & 7));
                    _localState.MountDataKnown = true;
                }
                if (demoMenu == "recast")
                {
                    // Real recast ids from the abilities table: 5 Provoke, 1 Berserk, 4 Aggressor, 3 Defender.
                    // Stamped with TickCount64, the same clock the 0x119 parser uses; WorldState.NowMs is a
                    // different (per-session elapsed) clock and mixing them makes every timer read as expired.
                    long recvMs = System.Environment.TickCount64;
                    _localState.AbilityRecast[5] = (12, recvMs);
                    _localState.AbilityRecast[1] = (240, recvMs);
                    _localState.AbilityRecast[4] = (170, recvMs);
                    _localState.AbilityRecast[3] = (95, recvMs);
                }
                if (demoMenu is "autotrans" or "autotranscat")
                    Vellichor.Net.AutoTranslate.Load(ProjectSettings.GlobalizePath("res://data"));
                if (demoMenu == "death") { _localState.Hp = 0; _localState.Hpp = 0; }
                if (demoMenu is "merits" or "meritcat")
                {
                    _localState.MeritPoints = 7; _localState.MaxMeritPoints = 30; _localState.LimitPoints = 4200;
                    // Real MERIT_TYPE ids: 0x0080 STR, 0x0082 DEX, 0x0084 VIT, 0x0040 Max HP, 0x0042 Max MP.
                    _localState.Merits[0x0080] = (2, 3);
                    _localState.Merits[0x0082] = (3, 4);
                    _localState.Merits[0x0084] = (1, 1);
                    _localState.Merits[0x0040] = (5, 5);
                    _localState.Merits[0x0042] = (2, 2);
                }
                if (demoMenu is "jobpoints" or "jobpointjob")
                {
                    _localState.JobPointsUnlocked = true;
                    _localState.JobPointPools[1] = (12500, 340, 1200);   // WAR
                    _localState.JobPointPools[7] = (3000, 60, 100);      // PLD
                    // JOBPOINT_TYPE = job * 0x20 + index; WAR is 0x20.
                    _localState.JobPoints[0x20] = (1, 100, 3);
                    _localState.JobPoints[0x21] = (1, 200, 5);
                    _localState.JobPoints[0x22] = (1, 400, 8);
                    _localState.JobPoints[0x23] = (1, 500, 10);
                }
                // VELLICHOR_HOUR / VELLICHOR_WEATHER drive the sky offline. GameTime is Earth seconds
                // since the Vana'diel epoch, so an hour is 144 of them.
                if (int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_HOUR"), out var vh))
                {
                    _localState.GameTime = (uint)(vh * 144);
                    _localState.GameTimeRecvMs = _localState.NowMs;
                    _localState.GameTimeKnown = true;
                }
                if (int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_WEATHER"), out var vw))
                    _localState.Weather = (ushort)vw;
                if (demoMenu == "auction")
                {
                    _localState.AuctionSales[0] = (16535, 1, 8500, 1);   // Bronze Sword, on sale
                    _localState.AuctionSales[1] = (4096, 12, 1200, 2);   // Fire Crystal stack, sold
                    _localState.AuctionSales[2] = (643, 1, 500, 3);      // Iron Ore, expired
                }
                if (demoMenu == "widescan")
                {
                    _localState.WideScan[100] = new XiHeadless.Game.WorldState.WideScanMob(100, 12, 1, 40, -30, "Orcish Fodder");
                    _localState.WideScan[101] = new XiHeadless.Game.WorldState.WideScanMob(101, 15, 1, -80, 60, "Orcish Grappler");
                    _localState.WideScan[102] = new XiHeadless.Game.WorldState.WideScanMob(102, 9, 1, 10, 5, "Wild Rabbit");
                }
                if (demoMenu == "sellconfirm")
                {
                    _localState.PendingSellItemId = 4096; _localState.PendingSellQty = 12;
                    _localState.SellAppraisePrice = 8;
                }
            }
        }
    }

    /// <summary>
    /// Player control via a CharacterBody3D: WASD moves camera-relative, MoveAndSlide handles WALLS,
    /// slopes and ground-snapping against the zone's trimesh colliders; gravity keeps us grounded.
    /// Writes WorldState.X/Z/Y/Rotation/Moving (which BuildPos sends) ONLY while actually moving —
    /// an idle client must send back the server's exact position, never relocate the character.
    /// Runs on the physics tick. Camera orbit (←/→, right-drag, wheel) + follow is applied here too.
    private void ControlAndFollow(XiHeadless.Game.WorldState ws, double delta)
    {
        EnsurePlayerBody(ws); // create + spawn on the ground the first time
        UpdatePlayerModel(ws); // swap the placeholder capsule for the real self character when MyLook resolves
        PlayerCombatMotion(ws); // our own swings/casts, the counterpart to the entity renderer doing everyone else
        DeathWatch(ws);         // KO opens the death menu, revive takes it away
        ReconnectWatch();       // UDP link drops are silence, not errors

        // Suppress movement/camera input while a menu is open or chat is focused.
        bool blockInput = (_menus?.AnyOpen == true) || (_hud is not null && _hud.ChatFocused);

        // Camera-relative move basis on the XZ plane.
        float turn = 1.8f * (float)delta;
        if (!blockInput && Input.IsKeyPressed(Key.Left)) _camYaw += turn;
        if (!blockInput && Input.IsKeyPressed(Key.Right)) _camYaw -= turn;
        // Keyboard zoom (PageUp/= in, PageDown out; wheel also works). `-` is reserved for the menu.
        float zoom = 40f * (float)delta;
        if (!blockInput && (Input.IsKeyPressed(Key.Pageup) || Input.IsKeyPressed(Key.Equal))) _camDist = Mathf.Max(1.5f, _camDist - zoom);
        if (!blockInput && Input.IsKeyPressed(Key.Pagedown)) _camDist = Mathf.Min(80f, _camDist + zoom);
        var fwd = new Vector3(Mathf.Sin(_camYaw), 0, Mathf.Cos(_camYaw));
        var right = new Vector3(-Mathf.Cos(_camYaw), 0, Mathf.Sin(_camYaw)); // camera screen-right

        var body = _playerBody!;

        // Movement (physical WASD, layout-independent; Shift sprints). Round-trip VERIFIED: walk ->
        // logout -> login lands at the same spot on the ground. When IDLE we do NOT write the
        // position, so BuildPos echoes the server's own position unchanged — standing still (or just
        // connecting) can never relocate the character; only actual movement writes a new position.
        var mv = Vector3.Zero;
        bool typing = _hud is not null && _hud.ChatFocused; // don't walk while typing in chat
        bool manualMove = Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.S)
                       || Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.D);
        if (_followId != 0)
        {
            // Follow: track the followed entity each tick, stopping within ~3.5y. Manual input, a blocked
            // input state, or the target leaving cancels it. Keeps following when it moves away again.
            if (manualMove || blockInput || !ws.Entities.TryGetValue(_followId, out var fe)) _followId = 0;
            else
            {
                var fpos = new Vector3(-fe.X, EntityRenderer.YSign * fe.Y, fe.Z);
                var d = (fpos - body.Position) with { Y = 0 };
                if (d.Length() > 3.5f) mv = d.Normalized();
            }
        }
        else if (_navTarget is { } nt)
        {
            // Auto-approach: walk straight toward the nav target (used by auto-engage to close to melee).
            // Any manual key cancels it. Arrived within ~3.5y (XZ) clears it.
            var d = (nt - body.Position) with { Y = 0 };
            // 2.2y, not 3.5y. The approach exists to walk into melee, and the server's melee check is
            // tighter than 3.5: stopping there left auto-engage hovering just outside range, never
            // triggering, and an engage sent from 4y landed no attacks at all.
            if (d.Length() < 2.2f || manualMove) _navTarget = null;
            else mv = d.Normalized();
        }
        else if (!typing && !blockInput)
        {
            if (_walkTest && _walkTestForce != Vector3.Zero) mv += _walkTestForce;
            else if (Input.IsPhysicalKeyPressed(Key.W) || _autoWalk || _autoRun) mv += fwd;
            if (Input.IsPhysicalKeyPressed(Key.S)) { mv -= fwd; _autoRun = false; } // back cancels auto-run
            if (Input.IsPhysicalKeyPressed(Key.D)) mv += right;
            if (Input.IsPhysicalKeyPressed(Key.A)) mv -= right;
        }
        bool moving = mv != Vector3.Zero;
        ws.Moving = moving;
        if (moving)
        {
            mv = mv.Normalized();
            if (_walkTest) _walkTestTravel = mv;
            float speed = _moveSpeed * (Input.IsKeyPressed(Key.Shift) ? 3f : 1f) * (_walkMode ? 0.45f : 1f);
            // Horizontal travel goes through MoveAndSlide so the zone's collider actually stops us and we
            // slide along walls instead of passing through them. Height still comes from the downward ray,
            // which follows terrain better than gravity does on FFXI's stepped ground.
            body.Velocity = new Vector3(mv.X, 0, mv.Z) * speed;
            body.MoveAndSlide();
            var cur = body.Position;
            if (GroundYAt(cur.X, cur.Z, cur.Y, out var gy)) { cur.Y = gy + 0.05f; body.Position = cur; }
            // Heading goes through the server's own worldAngle() formula. A plain atan2 lands about 30
            // degrees off, which is inside the tolerance for walking around but fails the melee facing
            // check the moment you try to hit something.
            var aheadG = cur + new Vector3(mv.X, 0, mv.Z);
            ws.Rotation = XiHeadless.Game.WorldState.HeadingTo(ws.X, ws.Z, -aheadG.X, aheadG.Z);
            // Face via the SAME heading->yaw the entities use, so player + everyone else share one convention
            // (tune EntityRenderer.HeadingOffset once and it fixes all facing).
            body.Rotation = new Vector3(0, EntityRenderer.HeadingToYaw(ws.Rotation), 0);
        }
        // Push the body's position into the OUTBOUND fields every frame, standing still included. This used
        // to run only while moving, which quietly corrupted the character's saved position: ZoneIn leaves
        // ws.Y holding the horizontal z and ws.Z holding the vertical, BuildPos puts ws.Y in the field the
        // server reads as loc.p.y (the vertical), and the send loop fires every 400ms whether or not anyone
        // touched a key. So a session spent standing still told the server its height was its z the whole
        // time, and the next login read the two back transposed. Zenku's stored vertical traded places with
        // its z on consecutive logins that way and ended up at 3629, far under the zone with no floor.
        GodotToSelf(body.Position, ws);
        if (_playerTag is not null && _playerTag.Text != ws.MyName) _playerTag.Text = ws.MyName;

        // Follow camera: orbit (yaw/pitch) behind the character at _camDist, looking at the torso.
        var p = body.GlobalPosition;
        var focus = p + new Vector3(0, 1.2f, 0);
        float cp = Mathf.Cos(_camPitch);
        var back = new Vector3(-Mathf.Sin(_camYaw) * cp, Mathf.Sin(_camPitch), -Mathf.Cos(_camYaw) * cp);
        // Spring arm: pull the camera in when the zone is between it and the character. Parked at a fixed
        // distance it ends up inside a wall or under the terrain, and all you see is the inside of the
        // world with the avatar hidden somewhere behind it.
        float dist = _camDist;
        if (GetWorld3D()?.DirectSpaceState is { } cs)
        {
            var q = PhysicsRayQueryParameters3D.Create(focus, focus + back * _camDist);
            q.Exclude = new Godot.Collections.Array<Rid> { body.GetRid() };   // never collide with ourselves
            var hit = cs.IntersectRay(q);
            // Only WALLS pull the camera in. The ground behind and below you is hit constantly on any slope,
            // and treating that as an obstruction yanked the camera onto the character's back (measured at
            // 1.17 of 6.5 in Tahrongi Canyon) so all you could see was a tunnel. A near-horizontal surface
            // is floor: leave the distance alone and just keep the camera above it instead.
            if (hit.Count > 0 && hit.ContainsKey("position"))
            {
                var hp = (Vector3)hit["position"];
                var hn = hit.ContainsKey("normal") ? (Vector3)hit["normal"] : Vector3.Up;
                // A hit only counts as an obstruction if it is a steep surface AND it is not below us.
                // Ground behind the character is struck constantly on any slope, and counting it pulled the
                // camera to 1.17 of 6.5 in Tahrongi Canyon, filling the screen with the character's back.
                bool steep = hn.Y < 0.7f;
                bool aboveFeet = hp.Y > focus.Y - 0.6f;
                if (steep && aboveFeet) dist = Mathf.Max(1.5f, focus.DistanceTo(hp) - 0.25f);
            }
        }
        var camPos = focus + back * dist;
        // Never let the camera sink below the floor under it, which is what put us inside the terrain
        // looking at its underside.
        if (GroundYAt(camPos.X, camPos.Z, camPos.Y, out var camGround) && camPos.Y < camGround + 0.25f)
            camPos.Y = camGround + 0.25f;
        _cam!.Position = camPos;
        _cam.LookAt(focus, Vector3.Up);
    }

    /// Creates the player CharacterBody3D once, spawned on the ground at the server position, and
    /// switches the camera off free-fly. Logs a spawn sanity line (server pos vs ground hit).
    private void EnsurePlayerBody(XiHeadless.Game.WorldState ws)
    {
        if (_playerBody is not null) return;
        _cam!.Active = false;
        var gpos = SelfToGodot(ws);
        float gx = gpos.X, gz = gpos.Z;
        bool g = GroundYAt(gx, gz, gpos.Y, out var gy);
        float spawnY = g ? gy : gpos.Y;
        GD.Print($"[player] '{ws.MyName}' serverXYZ=({ws.X:0.0},{ws.Y:0.0},{ws.Z:0.0}) godot=({gx:0.0},{gpos.Y:0.0},{gz:0.0}) " +
                 $"groundHit={(g ? gy.ToString("0.0") : "none")}. Move: WASD, orbit: ←/→ or right-drag, sprint: Shift.");

        var body = new CharacterBody3D { Position = new Vector3(gx, spawnY, gz) };
        // Capsule roughly a character tall, sitting above the origin because the origin is at the feet.
        body.AddChild(new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = 0.35f, Height = 1.8f },
            Position = new Vector3(0, 0.9f, 0),
        });
        // Precipitation follows the player rather than sitting at the world origin.
        CallDeferred(nameof(AnchorWeatherToPlayer));
        _playerCapsule = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.4f, Height = 2.0f },
            Position = new Vector3(0, 1f, 0),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(1.0f, 0.95f, 0.30f) },
        };
        body.AddChild(_playerCapsule);
        _playerTag = new Label3D
        {
            Text = ws.MyName, Position = new Vector3(0, 2.4f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 48, NoDepthTest = true,
        };
        body.AddChild(_playerTag);
        AddChild(body);
        _playerBody = body;
        // Ask for a ground snap now. Live, the colliders are built from the zone the SERVER named, well
        // before the character model arrives, so the snap BuildColliders requested was consumed while
        // _playerBody was still null and SettlePlayerOnGround returned without a word. That is why every
        // live spawn logged groundHit=none and never settled, while offline runs always did.
        _pendingGroundSnap = 2;
    }

    /// Once the self appearance (WorldState.MyLook, from the 0x0A zone-in GrapIDTbl) is known, build the
    /// real player character model, attach it to the player body, hide the placeholder capsule, and drive
    /// idle/walk from movement. One-shot upgrade; the capsule stays if the look never resolves.
    private void UpdatePlayerModel(XiHeadless.Game.WorldState ws)
    {
        if (_playerModel is null && _entityModels is not null && ws.MyLook.Known && !_playerModelTried)
        {
            _playerModelTried = true;
            var model = _entityModels.Get(ws.MyLook, ws.MyName);
            if (model is not null)
            {
                var (root, skel, _) = model.BuildInstance();
                _playerBody!.AddChild(root);
                _playerModel = root; _playerSkel = skel; _playerCharModel = model;
                if (model.FindClip("") is not null)
                {
                    _playerDriver = new Render.AnimationDriver();
                    _playerBody.AddChild(_playerDriver);
                    _playerClip = null;
                }
                if (_playerCapsule is not null) { _playerCapsule.Visible = false; }
                GD.Print($"[self-model] built: race={ws.MyLook.Race} face={ws.MyLook.Face} body={ws.MyLook.Body} bones={model.BoneCount} clips=[{string.Join(",", model.ClipNames)}]");
            }
            else GD.Print($"[self-model] MyLook known (race={ws.MyLook.Race}) but model unresolved — keeping capsule");
        }
        // A one-shot action motion (our own swing, cast or weaponskill) owns the driver until it finishes;
        // locomotion selection resumes after that so the swing is not cut off on the next frame.
        if (_playerActionUntilMs > Time.GetTicksMsec()) return;

        if (_playerDriver is not null && _playerCharModel is not null && _playerSkel is not null)
        {
            // Normal movement is running; walk mode (the /walk toggle) uses the slow wlk clip. Prefer run
            // otherwise (the wlk0 clip carries a ~90-deg body turn, so running also fixes stray facing).
            // Engaged and standing still uses the combat stance (btl0/btl1) from the battle-motion DAT, the
            // same weapon-ready pose retail shows between swings.
            string? want = ws.Moving
                ? (_walkMode ? _playerCharModel.FindClip("wlk", "mov", "run") : _playerCharModel.FindClip("run", "mov", "wlk"))
                : (_engaged ? _playerCharModel.FindClip("btl", "idl", "dw0") : _playerCharModel.FindClip("idl", "dw0", "brth"));
            want ??= _playerCharModel.FindClip("");
            if (want is not null && want != _playerClip && _playerCharModel.Clip(want) is { } c)
            {
                _playerDriver.Setup(_playerSkel, c.tracks, c.frames, c.fps);
                // Play BOTH halves, the same as every other entity does. FFXI splits a motion into a
                // lower-body "...0" and an upper-body "...1" clip that run together, and this path only ever
                // set the base, so the player ran with animated legs and a frozen torso and arms. These
                // models do carry run1/wlk1 siblings, contrary to the note on MotionHalves.
                var (_, upper) = _playerCharModel.MotionHalves(want);
                if (upper is not null && upper != want && _playerCharModel.Clip(upper) is { } uc)
                    _playerDriver.SetOverlay(uc.tracks, uc.frames, uc.fps);
                else _playerDriver.ClearOverlay();
                _playerDriver.Loop = true;
                _playerClip = want;
            }
        }
    }

    /// Builds ONE merged trimesh collider for the whole zone (walls/slopes/ground for the player).
    /// A single ConcavePolygonShape3D has an internal BVH, so queries are fast — vs. one collider per
    /// visual mesh, where each per-texture mesh spans the whole zone so their AABBs all overlap the
    /// player and defeat broadphase culling (that was the stutter). One-time per zone load.
    private void BuildColliders(Node zoneRoot)
    {
        if (!GodotObject.IsInstanceValid(zoneRoot)) return; // zone was freed (rapid re-zone) before we ran
        // Collect world-space faces on the main thread (scene access), but move the expensive BVH build
        // (ConcavePolygonShape3D.SetFaces — ~1.3s for a big zone's ~900k tris) OFF the main thread so it
        // never hitches gameplay. Attach the finished shape back on the main thread via CallDeferred.
        var faces = new System.Collections.Generic.List<Vector3>(1 << 16);
        CollectFaces(zoneRoot, faces);
        if (faces.Count == 0) return;
        var arr = faces.ToArray();
        System.Threading.Tasks.Task.Run(() =>
        {
            var shape = new ConcavePolygonShape3D();
            shape.SetFaces(arr);
            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(zoneRoot)) { shape.Dispose(); return; }
                var body = new StaticBody3D();
                body.AddChild(new CollisionShape3D { Shape = shape });
                zoneRoot.AddChild(body);
                // The player spawns before this collider exists, so its first ground raycast finds nothing
                // and it stands at the raw server Y, which can be inside the terrain. Re-snap now that the
                // floor is real. Physics needs a tick to index the new body, so let _Process consume it.
                _pendingGroundSnap = 2;
            }).CallDeferred();
        });
    }

    private static void CollectFaces(Node n, System.Collections.Generic.List<Vector3> faces)
    {
        if (n is MeshInstance3D mi && mi.Mesh is not null)
        {
            var xf = mi.GlobalTransform;
            foreach (var v in mi.Mesh.GetFaces()) faces.Add(xf * v);
        }
        foreach (var c in n.GetChildren()) CollectFaces(c, faces);
    }

    /// Give an entity renderer the shared model cache (created once from the corpus + FTABLE archive), so
    /// live entities can render real animated models with a capsule fallback.
    private void AttachModels(EntityRenderer r)
    {
        _entityModels ??= new EntityModelCache(_dat, _corpusDir, ProjectSettings.GlobalizePath("res://data/models"));
        r.Models = _entityModels;
    }

    // Self and entity positions use ONE convention: Y is the vertical, Z is the horizontal z. So this is
    // the same mapping EntityRenderer applies, and GodotToSelf below is its exact inverse.
    // VELLICHOR_AXISTEST=1 pins both against the real parsers.
    private static Vector3 SelfToGodot(XiHeadless.Game.WorldState ws)
        => new(-ws.X, EntityRenderer.YSign * ws.Y, ws.Z);

    private static void GodotToSelf(Vector3 g, XiHeadless.Game.WorldState ws)
    {
        // BuildPos sends ws.Y->@8 (server VERTICAL) and ws.Z->@12 (server HORIZONTAL-Z), which is what
        // the inbound parse now produces too, so this is the exact inverse of SelfToGodot.
        ws.X = -g.X;                       // server X  (mirror)
        ws.Y = EntityRenderer.YSign * g.Y; // server VERTICAL  (-> BuildPos @8)
        ws.Z = g.Z;                        // server HORIZONTAL-Z  (-> BuildPos @12)
    }

    /// Casts a ray DOWN from just above <paramref name="fromY"/> (the character's current height) to
    /// the first surface below — so we land on the ground at their feet, not the topmost arch/roof
    /// overhead. Small upward margin so a slight step-up still catches.
    // Locomotion check (VELLICHOR_WALKTEST=1): auto-run for a few seconds, then report the clip actually
    // playing and how far the skeleton's root bone twists the body away from the travel direction. The two
    // long-standing complaints (walk clip at run speed, body facing ~90 deg off) are both measurable here,
    // so they no longer need a human to squint at a screenshot.
    private bool _walkTest;
    private int _walkTestFrames;
    private Vector3 _walkTestTravel;
    private Vector3 _walkTestForce;   // direction the check is driving the player this leg

    /// Yaw of the skeleton's root bone in degrees. Bone 0 is the model root; a clip that rotates it turns
    /// the rendered body away from the direction the character is travelling.
    private float RootBoneYaw() =>
        _playerSkel is { } sk && sk.GetBoneCount() > 0
            ? Mathf.RadToDeg(sk.GetBoneGlobalPose(0).Basis.GetEuler().Y)
            : float.NaN;

    /// Combat animation check (VELLICHOR_SWINGTEST=1). Engages, pushes a synthetic melee result through the
    /// same CombatFx path the 0x028 parser uses, and reports the clip the player model lands on. Confirms
    /// the battle-motion DAT is merged and that a swing is visible without needing a live mob.
    private bool _swingTest;
    private int _swingFrames;

    private ulong _playerActionUntilMs;
    private int _playerSwingVariant;
    private long _lastPlayerFxSeq;

    /// Play a one-shot motion on our own character. The player model lives here rather than in the entity
    /// renderer, so the attacker-swing wiring there never reaches it; this is its counterpart.
    /// Point the weather emitter at the player so rain and snow fall where the camera is looking.
    private void AnchorWeatherToPlayer()
    {
        if (_sky is not null && _playerBody is not null) _sky.SetPrecipAnchor(_playerBody);
    }

    private void PlayerAction(string motion)
    {
        if (_playerDriver is null || _playerCharModel is null || _playerSkel is null) return;
        if (_playerCharModel.FindClip(motion) is not { } name) return;
        if (_playerCharModel.Clip(name) is not { } c) return;
        _playerDriver.Setup(_playerSkel, c.tracks, c.frames, c.fps);
        _playerDriver.Loop = false;
        _playerClip = name;
        double dur = c.fps > 0 ? c.frames / (double)c.fps : 0.5;
        _playerActionUntilMs = Time.GetTicksMsec() + (ulong)System.Math.Max(300.0, dur * 1000.0);
    }

    /// Watch the combat feed for actions WE performed and animate them. The entity renderer does the same
    /// for everyone else; both read the same CombatFx list the 0x028 parser fills.
    private bool _reconnecting;
    private long _linkLostAtMs;

    /// Watch the live link and recover it. The map link is UDP, so a drop is silence rather than an error:
    /// EntityBridge.LinkDropped fires after ten seconds of nothing from the server. Recovery re-runs the
    /// whole login, because the server has already torn the session down and there is nothing to resume.
    private void ReconnectWatch()
    {
        if (_bridge is null || _reconnecting) return;
        if (!_bridge.LinkDropped) { _linkLostAtMs = 0; return; }
        if (!_bridge.CanReconnect)
        {
            if (_linkLostAtMs == 0)
            {
                _linkLostAtMs = (long)Time.GetTicksMsec();
                GD.Print("[link] server went silent and there is no remembered session to reconnect with");
            }
            return;
        }
        _reconnecting = true;
        GD.Print("[link] server silent — reconnecting");
        _loading?.Begin("Reconnecting");
        System.Threading.Tasks.Task.Run(async () =>
        {
            bool ok = await _bridge.ReconnectAsync();
            Callable.From(() =>
            {
                GD.Print(ok ? "[link] reconnected" : $"[link] reconnect gave up: {_bridge.Status}");
                _loading?.Release(0);
                // Force a zone rebuild: the new session re-sends its own zone-in.
                if (ok) _loadedZone = int.MinValue;
                _reconnecting = false;
            }).CallDeferred();
        });
    }

    private bool _wasDead;

    /// FFXI opens the death menu the instant HP hits 0 and takes it away when you are back up. Watching Hpp
    /// rather than a packet means this works for every cause of death, including falling to a DoT tick.
    private void DeathWatch(XiHeadless.Game.WorldState ws)
    {
        bool dead = ws.Hpp == 0 && ws.MaxHp > 0;
        if (dead == _wasDead) return;
        _wasDead = dead;
        if (dead)
        {
            GD.Print("[death] KO (HP 0) - opening the death menu");
            PlayerAction("ded");
            _playerActionUntilMs = Time.GetTicksMsec() + 600000;   // hold the corpse pose until revived
            if (_menus is not null && !_menus.HasOpen<Vellichor.UI.Menus.DeathMenu>())
            {
                _menus.CloseAll();
                if (_menuCtx is not null) _menus.Open(new Vellichor.UI.Menus.DeathMenu(_menuCtx));
            }
        }
        else
        {
            GD.Print("[death] back up");
            _playerActionUntilMs = 0;
            _playerClip = null;                                     // force locomotion selection to re-apply
            if (_menus?.Top is Vellichor.UI.Menus.DeathMenu) _menus.CloseAll();
        }
    }

    private void PlayerCombatMotion(XiHeadless.Game.WorldState ws)
    {
        XiHeadless.Game.WorldState.CombatFxEvent[] fx;
        try { fx = System.Linq.Enumerable.ToArray(ws.CombatFx); } catch { return; }
        foreach (var e in fx)
        {
            if (e.Seq <= _lastPlayerFxSeq) continue;
            _lastPlayerFxSeq = e.Seq;
            if (e.Actor != ws.MyId || e.Target == ws.MyId) continue;
            if (e.Category == 4) { PlayerAction("mb"); continue; }      // casting
            int have = 0;
            while (have < 5 && _playerCharModel?.FindClip($"at{have}") is not null) have++;
            string motion = have == 0 ? "at0" : $"at{_playerSwingVariant++ % have}";
            PlayerAction(motion);
            // Says out loud that a real 0x028 of OURS reached the animation driver. Without it a live run
            // can only show the packet arriving, not that the swing actually played.
            XiHeadless.Log.Info($"[selfswing] 0x028 actor=0x{e.Actor:X} target=0x{e.Target:X} -> motion '{motion}' clip '{_playerClip}'");
            // Our own swing coming back off the wire IS the engage confirmation. 0x037's status byte never
            // reads 1 for the self here, so without this the auto-engage retry kept re-sending every 1.5s
            // for the whole fight.
            _autoEngaged = true;
        }
    }

    /// Sky check (VELLICHOR_SKYTEST=1). Walks the Vana'diel clock through a full day and every weather id,
    /// reporting the sun elevation, energy and fog the driver produces. Confirms the curve is monotonic
    /// through dawn and dusk and that each weather id maps to a distinct look.
    private bool _skyTest;

    /// Zone-change check (VELLICHOR_ZONETEST=1). Seeds the world with per-zone state that MUST NOT survive a
    /// zone line (entities, an open shop, a target) alongside state that MUST (party, buffs, inventory, gil),
    /// runs the same ZoneIn path the network uses, and reports what actually persisted. Also confirms the
    /// loading curtain comes up and comes back down.
    private bool _zoneTest;
    private int _zoneTestFrames;

    /// NPC motion check (VELLICHOR_NPCTEST=1). Server position updates arrive a couple of times a second,
    /// so this pushes an entity along a path at that rate and asserts three things: the rendered node
    /// chases rather than teleports, the walk clip is selected while it is moving and the idle when it
    /// stops, and a big jump (a spawn or warp) is still applied instantly instead of sliding across the map.
    private bool _npcTest;
    private int _npcFrames;
    private double _npcMaxStep;
    private bool _npcSawWalk, _npcSawIdle;

    /// Spell effect check (VELLICHOR_SPELLFX=1; VELLICHOR_FXTEST is a different, older particle demo).
    /// Fires one combat event per element through the same CombatFx path
    /// the action parser uses and reports the colour each produced, so the element mapping is verified
    /// against the real spell table rather than assumed.
    private bool _fxTest;
    private int _fxFrames;

    /// Target-of-target check (VELLICHOR_TOTTEST=1). Builds a real 0x00E entity update with the HP block
    /// present and BtTargetID set, feeds it through the actual parser, and confirms the field lands and the
    /// HUD renders the arrow line. Worth testing even though this server never fills the field, because the
    /// parse offset is the part that would be silently wrong.
    private bool _totTest;
    private int _totFrames;

    private void TotTestTick()
    {
        if (!_totTest) return;
        var ws = ActiveState;
        if (ws is null) return;
        _totFrames++;
        const uint mobId = 0x7001, victimId = 0x7002;
        if (_totFrames != 20) return;
        _totTest = false;

        // A victim for the mob to be fighting, so the readout can resolve a name.
        ws.Entities[victimId] = new XiHeadless.Game.Entity
        { Id = victimId, Index = 0x002, Name = "Poor Sod", Hpp = 40, TypeKnown = true, Allegiance = 1 };

        // 0x00E with UPDATE_POS|UPDATE_STATUS|UPDATE_HP: UniqueNo@4, ActIndex@8, mask@0x0A, Hpp@0x1E,
        // namePrefix@0x27, allegiance@0x29, claim target@0x2C. UPDATE_STATUS (0x02) is in the mask because
        // that is the bit the server writes 0x2C under, and the parser now reads it under the same bit.
        static byte[] Update(uint who, byte mask, uint claim)
        {
            var q = new byte[0x34];
            ServerPacketHeader(q, 0x00E);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(q, 4, 4), who);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(q, 8, 2), 0x001);
            q[0x0A] = mask;
            q[0x1E] = 77;
            q[0x29] = 0;                  // allegiance 0 = mob
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(q, 0x2C, 4), claim);
            return q;
        }
        var pkt = Update(mobId, 0x01 | 0x02 | 0x04, victimId);
        XiHeadless.Game.PacketParsers.Dispatch(0x00E, pkt, ws);

        bool parsed = ws.Entities.TryGetValue(mobId, out var mob) && mob.BtTargetId == victimId;
        // And the negative: an update WITHOUT UPDATE_STATUS must not touch the claim field, so a stale
        // value can never be presented as current.
        const uint otherId = 0x7003;
        XiHeadless.Game.PacketParsers.Dispatch(0x00E, Update(otherId, 0x01 | 0x04, victimId), ws);
        bool ignored = ws.Entities.TryGetValue(otherId, out var other) && other.BtTargetId == 0;
        GD.Print(ignored
            ? "[tottest] PASS claim field ignored when UPDATE_STATUS is not in the mask"
            : "[tottest] FAIL claim field read without UPDATE_STATUS");
        GD.Print(parsed
            ? $"[tottest] PASS BtTargetID parsed from 0x2C (0x{mob!.BtTargetId:X})"
            : $"[tottest] FAIL BtTargetID read {(ws.Entities.TryGetValue(mobId, out var m2) ? m2.BtTargetId : 0):X}, expected {victimId:X}");
        GD.Print(ws.Entities.TryGetValue(mobId, out var m3) && m3.Hpp == 77
            ? "[tottest] PASS the HP block still parses around it"
            : "[tottest] FAIL reading BtTargetID disturbed the HP block");

        // Point the HUD at the mob so the arrow line renders.
        ws.CurrentTargetId = mobId;
        GD.Print("[tottest] DONE");
    }

    private void FxTestTick()
    {
        if (!_fxTest) return;
        var ws = ActiveState;
        if (ws is null || _entityRenderer is null) return;
        _fxFrames++;
        const uint id = 0x5151;
        if (_fxFrames == 10)
        {
            ws.Entities[id] = new XiHeadless.Game.Entity
            {
                Id = id, Index = 0x151, Name = "Fx Target", Hpp = 100, TypeKnown = true, Allegiance = 1,
                // The real server reports terrain height; a synthetic entity at Y 0 sits 40 m under West
                // Ronfaure's hillside, so take the player's settled height back through the render sign.
                X = 0, Y = (_playerBody?.Position.Y ?? 0f) / Render.EntityRenderer.YSign, Z = 14, Rotation = 0,
                Look = new XiHeadless.Game.EntityLook { Known = true, Type = 1, Race = 2, Face = 1, Body = 5 },
            };
            return;
        }
        if (_fxFrames == 30)
        {
            // Real spell ids covering every element, straight out of spell_list.
            (uint spell, string name)[] probes =
            {
                (144, "Fire"), (149, "Blizzard"), (154, "Aero"), (159, "Stone"),
                (164, "Thunder"), (169, "Water"), (1, "Cure"), (245, "Dispel"),
            };
            int ok = 0;
            foreach (var (spell, name) in probes)
            {
                if (!Vellichor.UI.Menus.GameData.SpellElement.TryGetValue((int)spell, out var el))
                { GD.Print($"[fxtest] FAIL {name} (spell {spell}) has no element"); continue; }
                var c = Render.EffectFx.ElementColor(el);
                GD.Print($"[fxtest] {name,-10} spell {spell,4} element {el} -> ({c.R:0.00},{c.G:0.00},{c.B:0.00})");
                ws.AddCombatFx(id, 120, 0, ws.NowMs, ws.MyId, 4, spell);
                ok++;
            }
            GD.Print(ok == probes.Length
                ? $"[fxtest] PASS all {ok} probe spells resolved an element"
                : $"[fxtest] FAIL only {ok}/{probes.Length} resolved");
            GD.Print(Vellichor.UI.Menus.GameData.SpellElement.Count > 900
                ? $"[fxtest] PASS element table loaded ({Vellichor.UI.Menus.GameData.SpellElement.Count} spells)"
                : $"[fxtest] FAIL element table has only {Vellichor.UI.Menus.GameData.SpellElement.Count} spells");
            return;
        }
        if (_fxFrames == 60)
        {
            int emitters = 0;
            foreach (var c in _entityRenderer.GetChildren()) if (c is GpuParticles3D) emitters++;
            GD.Print(emitters >= 8
                ? $"[fxtest] PASS {emitters} burst emitters alive after 8 events"
                : $"[fxtest] FAIL only {emitters} emitter(s) spawned");
            GD.Print("[fxtest] DONE");
            _fxTest = false;
        }
    }

    private void NpcTestTick()
    {
        if (!_npcTest) return;
        var ws = ActiveState;
        if (ws is null || _entityRenderer is null) return;
        const uint id = 0x5150;
        _npcFrames++;

        if (_npcFrames == 10)
        {
            // An equipped humanoid look, so the model resolver produces a real skeleton with clips. A
            // synthetic entity with no look renders as a capsule and has no animation driver at all.
            ws.Entities[id] = new XiHeadless.Game.Entity
            {
                Id = id, Index = 0x150, Name = "Test Walker", Hpp = 100, TypeKnown = true, Allegiance = 1,
                X = 0, Y = (_playerBody?.Position.Y ?? 0f) / Render.EntityRenderer.YSign, Z = 30, Rotation = 0,
                Look = new XiHeadless.Game.EntityLook { Known = true, Type = 1, Race = 2, Face = 1, Body = 5 },
            };
            GD.Print("[npctest] spawned a walker 30y out");
            return;
        }
        if (_npcFrames is > 10 and < 260)
        {
            // Walk for the first stretch at roughly the rate the server reports positions, then stand still
            // for the rest, so both the walk and the idle selection get exercised.
            if (_npcFrames < 90 && _npcFrames % 20 == 0 && ws.Entities.TryGetValue(id, out var e))
            {
                e.Z -= 2f;
                e.Rotation = 64;
                ws.Entities[id] = e;
            }
            // Track the largest single-frame render step: with chasing it must stay well under the 2y jump.
            var p = _entityRenderer.PositionOf(id);
            if (p is { } cur)
            {
                if (_npcLastRender is { } prev) _npcMaxStep = System.Math.Max(_npcMaxStep, prev.DistanceTo(cur));
                _npcLastRender = cur;
            }
            string? clip = _entityRenderer.ClipOf(id);
            if (clip is not null && clip.StartsWith("run")) _npcSawWalk = true;
            if (clip is not null && clip.StartsWith("idl")) _npcSawIdle = true;
            return;
        }
        if (_npcFrames == 260)
        {
            GD.Print($"[npctest] largest single-frame render step {_npcMaxStep:0.000}y (server steps were 2y)");
            GD.Print(_npcMaxStep < 1.2
                ? "[npctest] PASS the node chases the reported position instead of teleporting"
                : $"[npctest] FAIL steps of {_npcMaxStep:0.00}y mean it is still snapping");
            GD.Print(_npcSawWalk ? "[npctest] PASS walk clip played while moving" : "[npctest] FAIL never played a walk clip");
            GD.Print(_npcSawIdle ? "[npctest] PASS idle clip played while stopped" : "[npctest] FAIL never played an idle clip");
            // A warp must be instant, not a slide.
            if (ws.Entities.TryGetValue(id, out var e2)) { e2.Z += 60f; ws.Entities[id] = e2; }
            return;
        }
        if (_npcFrames == 263)
        {
            var p = _entityRenderer.PositionOf(id);
            float err = p is { } cur ? Mathf.Abs(cur.Z - (-(-30f + 12f * 2f) - 60f)) : 999f;
            bool jumped = p is { } c2 && _npcLastRender is { } prev2 && prev2.DistanceTo(c2) > 12f;
            GD.Print(jumped
                ? "[npctest] PASS a 60y warp was applied instantly"
                : "[npctest] FAIL a warp was smoothed instead of applied");
            GD.Print("[npctest] DONE");
            _npcTest = false;
        }
    }

    private Vector3? _npcLastRender;

    private void ZoneTestTick()
    {
        if (!_zoneTest) return;
        var ws = ActiveState;
        if (ws is null) return;
        _zoneTestFrames++;

        if (_zoneTestFrames == 20)
        {
            // Per-zone state: should all be gone after the line.
            ws.Entities[0x1234] = new XiHeadless.Game.Entity { Id = 0x1234, Index = 0x34, Name = "Stale Mob", Hpp = 100, TypeKnown = true };
            ws.Entities[ws.MyId] = new XiHeadless.Game.Entity { Id = ws.MyId, Index = ws.MyIndex, Name = "Self", Hpp = 100, TypeKnown = true };
            ws.Shop[0] = (4096, 120);
            ws.CurrentTargetId = 0x1234;
            ws.ConTargetId = 0x1234;
            // Cross-zone state: should all survive.
            ws.PartyMembers[0x9999] = new XiHeadless.Game.PartyMember { Id = 0x9999, Hpp = 88 };
            ws.Inventory[(0, 5)] = 4096;
            ws.InventoryQty[(0, 5)] = 3;
            ws.Gil = 29963;
            ws.StatusIcons[0] = 40;
            GD.Print("[zonetest] seeded 1 entity, 1 shop row, a target, a party member, an item, gil and a buff");
            return;
        }
        if (_zoneTestFrames == 30)
        {
            // Drive the real zone-in parser rather than a hand-rolled reset, so the test covers the code the
            // server actually exercises. A minimal 0x00A: our id, index, position, then ZoneNo at 48.
            var pkt = new byte[120];
            ServerPacketHeader(pkt, 0x00A);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(pkt, 4, 4), ws.MyId);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(pkt, 8, 2), ws.MyIndex);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(pkt, 48, 4), 241);      // Windurst Woods
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(pkt, 60, 4), 1_000_000); // GameTime
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(pkt, 104, 2), 6);       // Rain
            XiHeadless.Game.PacketParsers.Dispatch(0x00A, pkt, ws);
            GD.Print($"[zonetest] fed a 0x00A for zone {ws.ZoneId}");

            // The stale mob has to go and WE have to stay. Asserting an empty table was wrong: the server
            // packs 0x00A into the same datagram as the zone-in char data, so a blanket clear deletes the
            // player it just sent us and nothing re-sends it while you stand still.
            bool clearedEntities = !ws.Entities.ContainsKey(0x1234) && ws.Entities.ContainsKey(ws.MyId);
            bool clearedShop = ws.Shop.Count == 0;
            bool clearedTarget = ws.CurrentTargetId == 0 && ws.ConTargetId == 0;
            bool keptParty = ws.PartyMembers.ContainsKey(0x9999);
            bool keptItem = ws.Inventory.TryGetValue((0, 5), out var it) && it == 4096;
            bool keptGil = ws.Gil == 29963;
            bool keptBuff = ws.StatusIcons[0] == 40;
            bool gotClock = ws.GameTimeKnown && ws.Weather == 6;

            void Check(bool ok, string what) => GD.Print(ok ? $"[zonetest] PASS {what}" : $"[zonetest] FAIL {what}");
            Check(clearedEntities, "stale entities cleared across the zone line, self kept");
            Check(clearedShop, "shop cleared");
            Check(clearedTarget, "target and con target cleared");
            Check(keptParty, "party survived");
            Check(keptItem, "inventory survived");
            Check(keptGil, "gil survived");
            Check(keptBuff, "buffs survived");
            Check(gotClock, "clock and weather arrived with the zone");
            return;
        }
        if (_zoneTestFrames == 34)
        {
            GD.Print(_loading is { Active: true }
                ? "[zonetest] PASS loading curtain is up during the swap"
                : "[zonetest] FAIL loading curtain never came up");
            return;
        }
        // Poll rather than sample one frame: the curtain fades over ~0.62s of real time, so a fixed frame
        // number turns "slower than I guessed" into "stuck" and tells you nothing about which it was.
        if (_zoneTestFrames > 34 && _zoneTestFrames < 240 && _loading is { Active: false })
        {
            GD.Print($"[zonetest] PASS loading curtain lifted (frame {_zoneTestFrames})");
            GD.Print("[zonetest] DONE");
            _zoneTest = false;
            return;
        }
        if (_zoneTestFrames == 240)
        {
            GD.Print("[zonetest] FAIL loading curtain stuck up after 240 frames");
            GD.Print("[zonetest] DONE");
            _zoneTest = false;
        }
    }

    private void SkySelfTest()
    {
        var ws = ActiveState;
        if (_sky is null || ws is null) { GD.Print("[skytest] FAIL no sky/state"); return; }
        float prev = -999f;
        bool rising = true;
        for (int h = 0; h < 24; h++)
        {
            ws.GameTime = (uint)(h * 144);
            ws.GameTimeRecvMs = ws.NowMs;
            ws.GameTimeKnown = true;
            _sky.Update(ws);
            GD.Print($"[skytest] {h:00}:00 pitch={_sky.SunPitchDeg,7:0.0} energy={_sky.SunEnergy:0.00} " +
                     $"exposure={_sky.Exposure:0.00} color=({_sky.SunColor.R:0.00},{_sky.SunColor.G:0.00},{_sky.SunColor.B:0.00})");
            if (h is > 6 and <= 12 && _sky.SunEnergy < prev) rising = false;
            if (h is >= 6 and <= 12) prev = _sky.SunEnergy;
        }
        GD.Print(rising ? "[skytest] PASS sun energy rises from dawn to noon" : "[skytest] FAIL sun energy not monotonic 06->12");

        // The sky colours must come from the ZONE'S OWN table when it has one, not the fallback curve. A
        // screenshot cannot show this (the sky is a thin band behind terrain at eye level), so assert the
        // colours the driver actually set against the table decoded straight from the DAT.
        if (_sky.UsingZoneLighting && _dat is not null &&
            _dat.ResolveFileId(Vellichor.Render.ZoneCatalog.FileIdFor(_loadedZone)) is { } zonePath &&
            System.IO.File.Exists(zonePath))
        {
            var keys = Vellichor.Dat.ZoneLighting.Decode(System.IO.File.ReadAllBytes(zonePath));
            int matched = 0, tried = 0;
            foreach (int h in new[] { 0, 6, 12, 18 })
            {
                ws.GameTime = (uint)(h * 144); ws.GameTimeRecvMs = ws.NowMs; _sky.Update(ws);
                var want = Vellichor.Dat.ZoneLighting.At(keys, h);
                var wantH = new Color(want.Horizon.R / 255f, want.Horizon.G / 255f, want.Horizon.B / 255f);
                tried++;
                if (_sky.SkyHorizon.IsEqualApprox(wantH)) matched++;
                else GD.Print($"[skytest] {h:00}:00 horizon {_sky.SkyHorizon} != table {wantH}");
            }
            GD.Print(matched == tried
                ? $"[skytest] PASS sky colours come from the zone's own table ({matched}/{tried} hours)"
                : $"[skytest] FAIL only {matched}/{tried} hours matched the zone table");
        }
        else GD.Print("[skytest] zone has no lighting table; sky is on the fallback curve");

        // Noon must be brighter and higher than midnight, which is the whole point of the cycle.
        ws.GameTimeKnown = true;
        ws.GameTime = 12 * 144; ws.GameTimeRecvMs = ws.NowMs; _sky.Update(ws);
        float noonE = _sky.SunEnergy, noonP = _sky.SunPitchDeg;
        ws.GameTime = 0; ws.GameTimeRecvMs = ws.NowMs; _sky.Update(ws);
        GD.Print(noonE > _sky.SunEnergy * 3f && noonP < _sky.SunPitchDeg
            ? $"[skytest] PASS noon brighter and higher than midnight ({noonE:0.00} vs {_sky.SunEnergy:0.00})"
            : $"[skytest] FAIL noon {noonE:0.00}/{noonP:0.0} vs midnight {_sky.SunEnergy:0.00}/{_sky.SunPitchDeg:0.0}");
        // Exposure is what actually reads on pre-lit unshaded terrain, so assert on it too.
        ws.GameTime = 12 * 144; ws.GameTimeRecvMs = ws.NowMs; _sky.Update(ws);
        float noonX = _sky.Exposure;
        ws.GameTime = 0; ws.GameTimeRecvMs = ws.NowMs; _sky.Update(ws);
        GD.Print(noonX > _sky.Exposure * 2f
            ? $"[skytest] PASS post-process exposure darkens at night ({noonX:0.00} -> {_sky.Exposure:0.00})"
            : $"[skytest] FAIL exposure barely moves ({noonX:0.00} -> {_sky.Exposure:0.00})");

        // Clear weather is no longer "no fog": a zone with a lighting table hazes the far field at its own
        // distance. So the thing to count is ids whose fog differs from the CLEAR baseline, not ids with any
        // fog at all, which would now be all of them and would prove nothing.
        ws.Weather = 0; _sky.Update(ws);
        float clearFog = _sky.FogDensity;
        var seen = new System.Collections.Generic.HashSet<float>();
        int wet = 0;
        for (int w = 0; w <= 19; w++)
        {
            ws.Weather = (ushort)w;
            _sky.Update(ws);
            seen.Add(_sky.FogDensity);
            if (Mathf.Abs(_sky.FogDensity - clearFog) > 1e-6f) wet++;
            GD.Print($"[skytest] weather {w,2} {Render.SkyDriver.Name(w),-14} fog={_sky.FogDensity:0.0000} " +
                     $"precip={(_sky.Precipitating ? _sky.PrecipAmount.ToString() : "off")}");
        }
        GD.Print(wet >= 12 && seen.Count >= 8
            ? $"[skytest] PASS {wet}/20 weather ids differ from the clear-weather baseline, {seen.Count} distinct fog levels"
            : $"[skytest] FAIL only {wet} weather ids do anything ({seen.Count} distinct)");
        ws.Weather = 0; _sky.Update(ws);
        GD.Print("[skytest] DONE");
    }

    /// VELLICHOR_HOLDCLIP=<name> pins the player model to one clip and holds it, for identifying what a
    /// motion set actually looks like. Frozen at a fixed fraction of the clip so the screenshot lands on the
    /// same beat of the swing every time.
    /// VELLICHOR_CLOSEUP=1 parks the follow camera close to the character at chest height. Used with
    /// VELLICHOR_HOLDCLIP and VELLICHOR_BATTLESET to identify what a motion set actually looks like, which
    /// the normal follow distance is far too far out to show.
    private void CloseUpTick()
    {
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_CLOSEUP") != "1") return;
        if (_playerBody is null || _cam is null) return;
        // Side-on at chest height with a narrow field of view. The earlier attempt kept the default 75 deg
        // FOV, which put the character at a few dozen pixels no matter how close the camera sat; a long lens
        // is what fills the frame. Side-on because a swing reads from the side and not from behind.
        var p = _playerBody.GlobalPosition + new Vector3(0, 0.95f, 0);
        _cam.Fov = 22f;
        // Stand in front of the character and slightly to its left, which is the angle a swing reads from.
        // The forward vector comes from the rendered skeleton, not the node yaw, because the FFXI root bone
        // carries a quarter turn that the node yaw compensates for (see EntityRenderer.HeadingOffset).
        var fwd = new Vector3(0, 0, 1);
        if (_playerSkel is { } sk && sk.GetBoneCount() > 0)
        {
            var basis = sk.GlobalTransform.Basis * sk.GetBoneGlobalPose(0).Basis;
            fwd = (-basis.Z with { Y = 0 }).Normalized();
        }
        var side = new Vector3(-fwd.Z, 0, fwd.X);
        _cam.Position = p + fwd * 3.4f + side * 2.2f + new Vector3(0, 0.5f, 0);
        _cam.LookAt(p, Vector3.Up);
        // Hide the HUD so it does not cover the model.
        if (_hud is not null) _hud.Visible = false;
    }

    private void HoldClipTick()
    {
        string? want = System.Environment.GetEnvironmentVariable("VELLICHOR_HOLDCLIP");
        if (want is null || _playerCharModel is null || _playerDriver is null || _playerSkel is null) return;
        if (_playerClip == want) return;
        if (_playerCharModel.FindClip(want) is not { } name || _playerCharModel.Clip(name) is not { } c) return;
        _playerDriver.Setup(_playerSkel, c.tracks, c.frames, c.fps);
        _playerDriver.Loop = true;
        _playerClip = name;
        _playerActionUntilMs = Time.GetTicksMsec() + 600000;   // stop locomotion from stealing it back
        GD.Print($"[holdclip] {name} ({c.frames} frames @ {c.fps} fps)");
    }

    private void SwingTestTick()
    {
        if (!_swingTest) return;
        var ws = ActiveState;
        if (ws is null || _playerCharModel is null) return;
        _swingFrames++;
        if (_swingFrames == 30)
        {
            bool hasAttack = _playerCharModel.FindClip("at0") is not null;
            bool hasStance = _playerCharModel.FindClip("btl") is not null;
            GD.Print(hasAttack && hasStance
                ? "[swingtest] PASS battle motions merged (at0 swing + btl stance present)"
                : $"[swingtest] FAIL missing motions: at0={hasAttack} btl={hasStance}");
            _engaged = true;
            return;
        }
        if (_swingFrames == 60)
        {
            GD.Print(_playerClip is { } c && c.StartsWith("btl")
                ? $"[swingtest] PASS engaged stance is '{c}'"
                : $"[swingtest] FAIL engaged stance is '{_playerClip}', expected btl");
            // Feed a landed melee hit from us onto a nearby entity, exactly as the action parser would.
            uint target = 0;
            try { foreach (var kv in ws.Entities) { if (kv.Key != ws.MyId) { target = kv.Key; break; } } } catch { }
            if (target == 0) { GD.Print("[swingtest] FAIL no entity to swing at"); _swingTest = false; return; }
            ws.AddCombatFx(target, 42, 0, ws.NowMs, ws.MyId, 1);
            GD.Print($"[swingtest] pushed a melee hit on 0x{target:X}");
            return;
        }
        if (_swingFrames == 70)
        {
            string clip = _playerClip ?? "(none)";
            GD.Print(clip.StartsWith("at")
                ? $"[swingtest] PASS attacker plays swing clip '{clip}'"
                : $"[swingtest] FAIL attacker plays '{clip}', expected an at* swing");
            _swingTest = false;
            GD.Print("[swingtest] DONE");
        }
    }

    private void WalkTestTick()
    {
        if (!_walkTest || _playerBody is null) return;
        _walkTestFrames++;
        if (_walkTestFrames == 40)
        {
            GD.Print($"[walktest] idle clip={_playerClip ?? "(none)"} rootBoneYaw={RootBoneYaw():0.0}");
            return;
        }
        if (_walkTestFrames < 40) return;
        // Walk each of the four directions in turn and check the rendered body against the travel vector:
        // forward should face forward, left should face left, and so on.
        const int hold = 60;                      // frames spent travelling before each sample
        int leg = (_walkTestFrames - 40) / hold;
        // One extra leg past the four run directions, with /walk engaged, so the toggle itself is covered.
        if (leg > WalkLegs.Length) { _walkTest = false; _walkMode = false; GD.Print("[walktest] DONE"); return; }
        bool walkLeg = leg == WalkLegs.Length;
        _walkMode = walkLeg;
        _walkTestForce = walkLeg ? WalkLegs[0].dir : WalkLegs[leg].dir;
        if ((_walkTestFrames - 40) % hold != hold - 1) return;
        ReportWalkLeg(walkLeg ? "walk-fwd" : WalkLegs[leg].name);
    }

    // The four travel directions the locomotion check walks, in world XZ.
    private static readonly (string name, Vector3 dir)[] WalkLegs =
    {
        ("forward", new Vector3(0, 0, 1)),
        ("back", new Vector3(0, 0, -1)),
        ("left", new Vector3(-1, 0, 0)),
        ("right", new Vector3(1, 0, 0)),
    };

    private void ReportWalkLeg(string legName)
    {
        string clip = _playerClip ?? "(none)";
        float bodyYaw = Mathf.RadToDeg(_playerBody.Rotation.Y);
        float rootYaw = RootBoneYaw();
        // World-space facing of the rendered character: the skeleton's own transform combined with the
        // root bone pose. This is what the player actually sees, as opposed to the node yaw we set.
        float worldYaw = float.NaN;
        if (_playerSkel is { } sk && sk.GetBoneCount() > 0)
            worldYaw = Mathf.RadToDeg((sk.GlobalTransform.Basis * sk.GetBoneGlobalPose(0).Basis).GetEuler().Y);
        float travelYaw = Mathf.RadToDeg(Mathf.Atan2(_walkTestTravel.X, _walkTestTravel.Z));
        // Compare the actual forward vectors rather than two Euler angles, which can differ by a convention
        // rather than a real error. Godot's forward is -Z, so dot ~ +1 means the body faces where it walks.
        float dot = float.NaN;
        if (_playerSkel is { } sk2 && sk2.GetBoneCount() > 0)
        {
            var basis = sk2.GlobalTransform.Basis * sk2.GetBoneGlobalPose(0).Basis;
            dot = (-basis.Z).Normalized().Dot(_walkTestTravel.Normalized());
        }
        float off = Mathf.RadToDeg(Mathf.Acos(Mathf.Clamp(dot, -1f, 1f)));
        string verdict = off < 20f ? "PASS" : "FAIL";
        GD.Print($"[walktest] {verdict} {legName,-8} clip={clip,-5} bodyYaw={bodyYaw,6:0.0} " +
                 $"travelYaw={travelYaw,6:0.0} charWorldYaw={worldYaw,6:0.0} forwardDot={dot,5:0.00} offBy={off:0.0}deg");
        // The /walk toggle has to actually change the clip, not just the speed. Run legs must land on a run
        // clip and the walk leg on a walk clip; a switch that silently keeps running is the regression this
        // catches.
        // Both halves must be live. Legs-only locomotion is the "it only moves the legs" report.
        var (_, upperHalf) = _playerCharModel is { } pcm ? pcm.MotionHalves(clip) : (null, null);
        bool overlay = _playerDriver?.HasOverlay ?? false;
        if (upperHalf is not null && !overlay)
            GD.Print($"[walktest] FAIL {legName}: upper half '{upperHalf}' exists but no overlay is playing (legs only)");
        else if (upperHalf is not null)
            GD.Print($"[walktest] PASS {legName,-8} upper+lower both playing ({clip} + {upperHalf})");
        string wantPrefix = _walkMode ? "wlk" : "run";
        if (!clip.StartsWith(wantPrefix))
            GD.Print($"[walktest] FAIL {legName}: clip '{clip}' is not a {wantPrefix} clip");
        else if (_walkMode)
            GD.Print($"[walktest] PASS {legName,-8} /walk switched locomotion to '{clip}'");
    }

    // Frames to wait before re-snapping the player once the zone collider is attached (see BuildColliders).
    private int _pendingGroundSnap;

    /// Put the player back on the floor after the zone collider arrives. Searches upward as well as down,
    /// because a spawn Y taken from the server can land under the terrain.
    private void SettlePlayerOnGround()
    {
        var body = _playerBody;
        if (body is null) return;
        var p = body.Position;
        // Prefer the floor right under our feet, the same short cast movement uses, so a character standing
        // indoors is not lifted onto the roof. Only when that finds nothing (the spawn Y was inside the
        // terrain, so the ray never leaves the mesh) fall back to a cast from well above the zone.
        // Last resort, from the very top of the zone. A character whose stored height is wrong can be far
        // enough under the terrain that both casts above start below the floor and travel further down,
        // finding nothing: Zzthenenfen sat about 57 units under Windurst Woods, so even the +40 retry
        // missed. Dropping a ray from above the zone bounds always catches the world from outside it. It
        // stays last because it is the one cast that can land a character standing indoors on the roof.
        if (!GroundYAt(p.X, p.Z, p.Y, out var gy) && !GroundYAt(p.X, p.Z, p.Y + 40f, out gy)
            && !GroundYAt(p.X, p.Z, _zoneBounds.End.Y + 10f, out gy))
        {
            GD.Print($"[player] ground settle: still no floor here (at x={p.X:0.0} z={p.Z:0.0} y={p.Y:0.0}, " +
                     $"zone bounds y {_zoneBounds.Position.Y:0.0}..{_zoneBounds.End.Y:0.0}, colliders={CountColliders()})");
            return;
        }
        if (Mathf.Abs(gy + 0.05f - p.Y) < 0.01f) return;
        body.Position = new Vector3(p.X, gy + 0.05f, p.Z);
        GD.Print($"[player] ground settle: y {p.Y:0.0} -> {gy + 0.05f:0.0}");
    }

    /// How many collision bodies the loaded zone actually has. The spawn raycast finding nothing means
    /// either the character is outside the mesh or the deferred collider build has not landed yet, and
    /// those two need different fixes, so the failure line says which.
    private int CountColliders()
    {
        int n = 0;
        void Walk(Node x) { if (x is StaticBody3D) n++; foreach (var c in x.GetChildren()) Walk(c); }
        if (_zoneNode is not null) Walk(_zoneNode);
        return n;
    }

    private bool GroundYAt(float gx, float gz, float fromY, out float groundY)
    {
        groundY = 0;
        var space = GetWorld3D()?.DirectSpaceState;
        if (space is null) return false;
        var from = new Vector3(gx, fromY + 4f, gz);
        var to = new Vector3(gx, _zoneBounds.Position.Y - 50f, gz);
        var q = PhysicsRayQueryParameters3D.Create(from, to);
        // Exclude the player. Its own capsule is the first thing a downward ray from head height meets, so
        // the cast reported ground 1.8y ABOVE the feet and each frame lifted the character onto itself:
        // a measured climb of ~110 yalms a second, which is 1.85 per frame at 60fps.
        if (_playerBody is { } self) q.Exclude = new Godot.Collections.Array<Rid> { self.GetRid() };
        var hit = space.IntersectRay(q);
        if (hit.Count == 0 || !hit.ContainsKey("position")) return false;
        groundY = ((Vector3)hit["position"]).Y;
        return true;
    }

    /// Mouse camera control while in world: right-drag orbits (yaw/pitch), wheel zooms.
    public override void _Input(InputEvent e)
    {
        if (ActiveState is null || _zoneNode is null) return;
        if (_menus?.AnyOpen == true && e is InputEventMouse) return; // let the menu GUI take mouse input
        if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Right)
        {
            _orbiting = mb.Pressed;
            Input.MouseMode = _orbiting ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        }
        else if (e is InputEventMouseMotion mm && _orbiting)
        {
            _camYaw -= mm.Relative.X * 0.005f;
            _camPitch = Mathf.Clamp(_camPitch - mm.Relative.Y * 0.005f, -0.4f, 1.4f);
        }
        else if (e is InputEventMouseButton wheel && wheel.Pressed && wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            if (wheel.ButtonIndex == MouseButton.WheelUp) _camDist = Mathf.Max(1.5f, _camDist / 1.15f);
            else _camDist = Mathf.Min(80f, _camDist * 1.15f);
        }
        else if (e is InputEventMouseButton lc && lc.Pressed && lc.ButtonIndex == MouseButton.Left)
        {
            TargetNearestTo(lc.Position); // click-to-target: pick the entity closest to the cursor
        }
        else if (e is InputEventKey k && k.Pressed && !k.Echo && !(_hud is not null && _hud.ChatFocused))
        {
            HandleGameKey(k);
        }
    }

    /// Retail-style keyboard commands (FFXI is keyboard-first). The action keys are rebindable via
    /// KeyBindings (Config menu); Escape / Enter / Y / N stay fixed. (Ctrl OR Cmd accepted for macOS.)
    private void HandleGameKey(InputEventKey k)
    {
        bool ctrl = k.CtrlPressed || k.MetaPressed;

        // Rebind capture: the Config menu armed a key change; the next press binds it (Esc cancels).
        if (_rebindAction is { } ra)
        {
            if (k.Keycode != Key.Escape && k.Keycode != Key.None)
                Vellichor.Controls.KeyBindings.Set(ra, k.Keycode, ctrl);
            _rebindAction = null;
            _hud?.SetRebindHint("");
            _menus?.Open(new Vellichor.UI.Menus.ConfigMenu(_menuCtx!)); // reopen so the new binding shows
            return;
        }

        bool menuOpen = _menus?.AnyOpen == true;
        var action = Vellichor.Controls.KeyBindings.Match(k.Keycode, ctrl);

        // The main-menu key toggles whether a menu is open or closed (retail). KpSubtract also opens it.
        if (action == Vellichor.Controls.GameAction.MainMenu || (k.Keycode == Key.KpSubtract && !ctrl))
        {
            _menus?.Toggle(new Vellichor.UI.Menus.MainMenu(_menuCtx!));
            return;
        }
        // While a menu is open, arrows/Enter/Esc are the MenuManager's; swallow other game keys.
        if (menuOpen) return;

        // Fixed keys (not rebindable): party invite Y/N, Escape cancel chain.
        if (!ctrl && k.Keycode == Key.Y && ActiveState is { PartyInvitePending: true } sy)
        { _bridge?.RespondPartyInvite(true); sy.PartyInvitePending = false; GD.Print("[party] accepted invite"); return; }
        if (!ctrl && k.Keycode == Key.N && ActiveState is { PartyInvitePending: true } sn)
        { _bridge?.RespondPartyInvite(false); sn.PartyInvitePending = false; GD.Print("[party] declined invite"); return; }
        // Trade uses the same two keys, and only when no party invite is up so the prompt is never
        // ambiguous. Y accepts the request, then confirms the contents once the window is open.
        if (!ctrl && k.Keycode is Key.Y or Key.N && ActiveState is { PartyInvitePending: false } st
            && (st.TradeRequested || st.TradeOpen))
        {
            bool yes = k.Keycode == Key.Y;
            if (st.TradeRequested)
            {
                _bridge?.TradeRespond(yes ? Vellichor.Net.EntityBridge.TradeAccept : Vellichor.Net.EntityBridge.TradeCancel, st.TradeCounter);
                st.TradeRequested = false;
                if (!yes) st.TradeReset();
                GD.Print($"[trade] {(yes ? "accepted" : "declined")} the request");
            }
            else
            {
                _bridge?.TradeRespond(yes ? Vellichor.Net.EntityBridge.TradeConfirm : Vellichor.Net.EntityBridge.TradeCancel, st.TradeCounter);
                if (!yes) st.TradeReset();
                GD.Print($"[trade] {(yes ? "confirmed the contents" : "cancelled")}");
            }
            return;
        }
        if (k.Keycode == Key.Escape) // dismiss a sell prompt, else release an active event, else deselect
        {
            if (ActiveState is { } s)
            {
                if (s.SellConfirmReady) ClearSellPrompt(s);
                else if (s.EventActive) EndCurrentEvent(s);
                else s.CurrentTargetId = 0;
            }
            return;
        }

        // Answering an NPC option menu: while an event is running, a bare number key sends that option.
        // The option TEXT lives in the event script, which is not decoded yet, so the choices are offered by
        // number and the HUD says so. The number is what the server acts on either way: it validates the
        // reply against the event id and passes the option straight to the zone script, so a quest branch
        // taken by number is the same branch a labelled menu would take.
        if (!ctrl && !k.AltPressed && k.Keycode is >= Key.Key0 and <= Key.Key9 && ActiveState is { EventActive: true } es)
        {
            uint option = (uint)(k.Keycode - Key.Key0);
            _bridge?.EndEvent(es.EventNpcId, es.EventNpcIndex, es.EventId, mode: 1, endPara: option);
            GD.Print($"[event] answered event {es.EventId} with option {option}");
            return;
        }

        // Macro palettes: Ctrl+1..0 = palette 0, Alt+1..0 = palette 1 (retail-style).
        if (k.Keycode is >= Key.Key0 and <= Key.Key9 && (ctrl || k.AltPressed))
        {
            int digit = (int)(k.Keycode - Key.Key0);          // 0..9
            int slot = digit == 0 ? 9 : digit - 1;     // key 1 -> slot 0, key 0 -> slot 9
            RunMacro(k.AltPressed ? 1 : 0, slot);
            return;
        }

        switch (action)
        {
            case Vellichor.Controls.GameAction.Magic: _menus?.Open(new Vellichor.UI.Menus.MagicMenu(_menuCtx!)); break;
            case Vellichor.Controls.GameAction.Abilities: _menus?.Open(new Vellichor.UI.Menus.AbilitiesMenu(_menuCtx!)); break;
            case Vellichor.Controls.GameAction.WeaponSkill: _menus?.Open(new Vellichor.UI.Menus.WeaponSkillsMenu(_menuCtx!)); break;
            case Vellichor.Controls.GameAction.Items: _menus?.Open(new Vellichor.UI.Menus.ItemsMenu(_menuCtx!)); break;
            case Vellichor.Controls.GameAction.Attack: ToggleEngage(); break;
            case Vellichor.Controls.GameAction.RangedAttack: RangedAttack(); break;
            case Vellichor.Controls.GameAction.Check: CheckTarget(); break;
            case Vellichor.Controls.GameAction.Rest: _bridge?.SendRest(); break;
            case Vellichor.Controls.GameAction.Target: CycleTarget(); break;
            case Vellichor.Controls.GameAction.Sit: SitCmd(); break;
            case Vellichor.Controls.GameAction.Follow: ToggleFollow(); break;
            case Vellichor.Controls.GameAction.AutoRun: _autoRun = !_autoRun; GD.Print($"[move] auto-run {(_autoRun ? "on" : "off")}"); break;
            case Vellichor.Controls.GameAction.Walk: _walkMode = !_walkMode; GD.Print($"[move] {(_walkMode ? "walk" : "run")} mode"); break;
            case Vellichor.Controls.GameAction.EditHud: _hud?.ToggleHudEdit(); break;
            case Vellichor.Controls.GameAction.Help: _hud?.ToggleHelp(); break;
            case Vellichor.Controls.GameAction.Map: _map?.Toggle(); break;
            case Vellichor.Controls.GameAction.HotbarPalette: _hud?.CycleHotbarPalette(); break;
        }
    }

    private Vellichor.Controls.GameAction? _rebindAction; // set while the Config menu is capturing a new key

    /// Arm rebind capture for an action: close menus, show a HUD hint, wait for the next keypress.
    private void BeginRebindCmd(Vellichor.Controls.GameAction a)
    {
        _menus?.CloseAll();
        _hud?.ReleaseChatFocus(); // capture is skipped while chat is focused, so make sure it isn't
        _rebindAction = a;
        _hud?.SetRebindHint($"Press a key for \"{ActionLabel(a)}\"   (Esc to cancel)");
    }

    private static string ActionLabel(Vellichor.Controls.GameAction a)
    {
        foreach (var (act, label) in Vellichor.Controls.KeyBindings.All) if (act == a) return label;
        return a.ToString();
    }

    /// Cast a spell on a specific entity (sub-target picker): 0x01A CastMagic aimed at the chosen id.
    private void CastSpellOn(ushort spellId, uint targetId)
    {
        var ws = ActiveState;
        if (_bridge is null || ws is null || targetId == 0) return;
        ushort tidx = targetId == ws.MyId ? ws.MyIndex
            : ws.Entities.TryGetValue(targetId, out var te) ? te.Index : ws.MyIndex;
        _bridge.SendAction(Vellichor.Net.EntityBridge.ActCastMagic, targetId, tidx, spellId);
        GD.Print($"[action] cast spell {spellId} on 0x{targetId:X}");
    }

    /// Cast a spell on the current target (or self if none): 0x01A category CastMagic, param = spell id.
    private void CastSpell(ushort spellId)
    {
        var ws = ActiveState;
        if (_bridge is null || ws is null) return;
        uint tid = ws.CurrentTargetId != 0 ? ws.CurrentTargetId : ws.MyId;
        ushort tidx = ws.MyIndex;
        if (tid != ws.MyId && ws.Entities.TryGetValue(tid, out var te)) tidx = te.Index;
        _bridge.SendAction(Vellichor.Net.EntityBridge.ActCastMagic, tid, tidx, spellId);
        GD.Print($"[action] cast spell {spellId} on 0x{tid:X}");
    }

    /// Use a job ability (0x01A category JobAbility). Target by the ability's target type: 1=self,
    /// 4=enemy (current target), 2=party/target. Falls back to self when no valid target is set.
    private void UseAbility(ushort abilityId)
    {
        var ws = ActiveState;
        if (_bridge is null || ws is null) return;
        uint tid = ws.MyId; ushort tidx = ws.MyIndex;
        bool wantsTarget = !XiHeadless.Game.Actions.Abilities.TryGetValue((XiHeadless.Game.Ability)abilityId, out var ai) || ai.ValidTarget != 1;
        if (wantsTarget && ws.CurrentTargetId != 0 && ws.Entities.TryGetValue(ws.CurrentTargetId, out var te))
        { tid = te.Id; tidx = te.Index; }
        _bridge.SendAction(Vellichor.Net.EntityBridge.ActJobAbility, tid, tidx, abilityId);
        ws.AbilityUsedMs[(XiHeadless.Game.Ability)abilityId] = System.Environment.TickCount64; // client-side recast clock
        GD.Print($"[action] ability {abilityId} on 0x{tid:X}");
    }

    /// Use a weapon skill (0x01A category Weaponskill) on the current target. Needs a target + 1000 TP
    /// (the server enforces TP; we require a target here so the WS isn't wasted).
    private void UseWeaponskill(ushort wsId)
    {
        var ws = ActiveState;
        if (_bridge is null || ws is null || ws.CurrentTargetId == 0) return;
        if (!ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) return;
        _bridge.SendAction(Vellichor.Net.EntityBridge.ActWeaponskill, te.Id, te.Index, wsId);
        GD.Print($"[action] weaponskill {wsId} on {te.Name}");
    }

    /// Use an inventory item (consumable) on yourself by item id (0x037). Live only.
    private void UseItem(ushort itemId)
    {
        _bridge?.UseItem(itemId);
        GD.Print($"[action] use item {itemId}");
    }

    /// Equip an inventory item (container, invSlot) into an equipment slot (0x050). Live only.
    private void EquipGear(int equipSlot, byte container, byte invSlot)
    {
        _bridge?.EquipItem((byte)equipSlot, invSlot, container);
        GD.Print($"[action] equip inv({container},{invSlot}) -> slot {equipSlot}");
    }

    /// Capture the currently-worn gear into gear set N (by item id, so it survives slot shuffles).
    private void SaveGearSetCmd(int n)
    {
        var ws = ActiveState;
        if (ws is null) return;
        var items = new ushort[16];
        for (int s = 0; s < 16; s++) items[s] = ws.EquippedItemId(s);
        Vellichor.Controls.GearSets.Save(n, items);
        GD.Print($"[gear] saved set {n}");
    }

    /// Equip every piece of gear set N that can be found in the bags (finds each item id, then equips it).
    private void EquipGearSetCmd(int n)
    {
        var ws = ActiveState;
        if (ws is null || Vellichor.Controls.GearSets.Get(n) is not { } set) return;
        int equipped = 0;
        for (int eslot = 0; eslot < 16; eslot++)
        {
            ushort id = set[eslot];
            if (id == 0 || ws.EquippedItemId(eslot) == id) continue; // empty or already worn
            (byte c, byte s)? found = null;
            try
            {
                foreach (var kv in ws.Inventory)
                    if (kv.Value == id && kv.Key.slot != 0) { found = (kv.Key.container, kv.Key.slot); break; }
            }
            catch { }
            if (found is { } loc) { EquipGear(eslot, loc.c, loc.s); equipped++; }
        }
        GD.Print($"[gear] equip set {n}: {equipped} pieces");
    }

    /// Offline verification of the addon LOADER: scan addons/+plugins/, load each into its own sandbox, and
    /// confirm the sample 'ping' addon's packet hook + prerender fire. Run with VELLICHOR_LOADERTEST=1.
    /// Search-server verification. The bit-stream half is offline and definitive (it is pinned to bytes
    /// produced by the server's own packBitsLE). The live half opens a real connection to the search port
    /// and runs a /sea all: a reply whose MD5 checks out proves our blowfish keying and framing are right,
    /// because the server drops anything it cannot validate. Run with VELLICHOR_SEARCHTEST=1, and add
    /// VELLICHOR_SEARCHLIVE=1 to include the network half.
    private static void SearchSelfTest()
    {
        Vellichor.UI.Menus.GameData.Load(ProjectSettings.GlobalizePath("res://data"));
        GD.Print($"[searchtest] {Vellichor.Net.SearchClient.BitStreamSelfTest()}");
        GD.Print("[searchtest] request(all,nonce=0x11223344)=" +
                 Vellichor.Net.SearchClient.DumpRequestHex(new Vellichor.Net.SearchClient.Query(), 0x11223344));
        GD.Print("[searchtest] request(name=Zenku,nonce=0x11223344)=" +
                 Vellichor.Net.SearchClient.DumpRequestHex(new Vellichor.Net.SearchClient.Query { Name = "Zenku" }, 0x11223344));
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_SEARCHLIVE") != "1")
        {
            GD.Print("[searchtest] DONE (offline only; set VELLICHOR_SEARCHLIVE=1 for the live half)");
            return;
        }
        try
        {
            var client = new Vellichor.Net.SearchClient("ffxi.network-gnomes.com");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var found = client.Search(new Vellichor.Net.SearchClient.Query(), 20000);
            GD.Print($"[searchtest] live round trip took {sw.ElapsedMilliseconds} ms");
            GD.Print($"[searchtest] live /sea all returned {found.Count} player(s)");
            foreach (var r in found)
                GD.Print($"[searchtest]   {r.Name} lv{r.MainLvl}/{r.SubLvl} job {r.MainJob}/{r.SubJob} zone {r.Zone} id {r.Id}");
            GD.Print(found.Count > 0 ? "[searchtest] PASS live search decoded" : "[searchtest] live search returned nothing");
            foreach (var r in found)
            {
                string c = client.SearchComment(r.Id);
                if (c.Length > 0) GD.Print($"[searchtest] comment for {r.Name} ({r.Id}): {c}");
            }
            if (System.Environment.GetEnvironmentVariable("VELLICHOR_AHPROBE") == "1")
                for (byte cat = 1; cat <= 100; cat++)
                {
                    var rows = client.AuctionBrowse(cat);
                    if (rows.Count == 0) continue;
                    string sample = string.Join(", ", System.Linq.Enumerable.Select(
                        System.Linq.Enumerable.Take(rows, 3), x => Vellichor.UI.Menus.GameData.ItemName(x.ItemId)));
                    GD.Print($"[ahcat] {cat}\t{rows.Count}\t{sample}");
                    if (cat != 38) continue;
                    foreach (var row in System.Linq.Enumerable.Take(rows, 4))
                    {
                        var hist = client.AuctionHistory(row.ItemId, false);
                        GD.Print($"[ahhist] {Vellichor.UI.Menus.GameData.ItemName(row.ItemId)}: {hist.Count} sale(s)");
                        foreach (var h in hist) GD.Print($"[ahhist]   {h.Price}g  {h.Seller} -> {h.Buyer}");
                    }
                }
        }
        catch (System.Exception e) { GD.Print($"[searchtest] FAIL live: {e.GetType().Name}: {e.Message}"); }
        GD.Print("[searchtest] DONE");
    }

    /// Concurrency check for the Lua gate (VELLICHOR_LUARACE=1). Hammers one AddonHost from a simulated
    /// network thread (packet hooks) while the main thread runs prerender ticks and evaluates chunks, which
    /// is exactly the overlap that used to corrupt the LuaJIT state. A pass means every call completed, the
    /// addon's own counters add up, and the state is still usable afterwards.
    /// Reconnect check (VELLICHOR_LINKTEST=1). The map link is UDP, so a drop is silence: the whole
    /// decision rests on the timeout predicate and on whether a session was remembered. Both are covered
    /// here. Actually severing a live link is not exercised, because that costs a five minute session-clear
    /// wait on the real server.
    /// Frame-time probe (VELLICHOR_PERF=<seconds>). Samples render time over a window and reports the
    /// median and worst frame plus the draw counts, so a draw-distance change can be judged against numbers
    /// rather than a hunch.
    private double _perfFor;
    private readonly System.Collections.Generic.List<double> _perfSamples = new();

    private void PerfTick(double delta)
    {
        if (_perfFor <= 0) return;
        _perfSamples.Add(delta * 1000.0);
        _perfFor -= delta;
        if (_perfFor > 0) return;
        _perfFor = 0;
        if (_perfSamples.Count < 5) { GD.Print("[perf] not enough samples"); return; }
        _perfSamples.Sort();
        double med = _perfSamples[_perfSamples.Count / 2];
        double p95 = _perfSamples[(int)(_perfSamples.Count * 0.95)];
        double worst = _perfSamples[^1];
        GD.Print($"[perf] {_perfSamples.Count} frames: median {med:0.00} ms ({1000.0 / System.Math.Max(0.01, med):0} fps), " +
                 $"p95 {p95:0.00} ms, worst {worst:0.00} ms");
        GD.Print($"[perf] draw calls {Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0}, " +
                 $"primitives {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame):0}, " +
                 $"objects {Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame):0}, " +
                 $"video mem {Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576.0:0} MB");
        GD.Print("[perf] DONE");
        GetTree().Quit();   // the probe owns the run; no screenshot needed
    }

    /// d_msg decoder check (VELLICHOR_DMSGTEST=1). Decodes two real shipped tables and asserts on strings
    /// read out of them, so the container format is verified against the game's own files rather than a spec.
    private void DMsgSelfTest()
    {
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[dmsgtest] PASS {what}" : $"[dmsgtest] FAIL {what}");
        }

        // 337/68 is a Unity dialog table; 6500 is a large global message table.
        foreach (var (fileId, expectCount, needle) in new (int, int, string)[]
                 {
                     (7039, 550, "Expertly played, comrades!"),
                     (6500, 15869, "mog tablet"),
                 })
        {
            byte[] raw;
            try { raw = _dat!.ReadFileId(fileId) ?? System.Array.Empty<byte>(); }
            catch (System.Exception e) { GD.Print($"[dmsgtest] FAIL file {fileId}: {e.GetType().Name}"); fails++; continue; }
            var t = Vellichor.Dat.DMsgDecoder.Decode(raw);
            if (t is null) { GD.Print($"[dmsgtest] FAIL file {fileId} not recognised as d_msg"); fails++; continue; }
            Check(t.Count == expectCount, $"file {fileId} entry count {t.Count} (expected {expectCount})");
            int withText = 0;
            bool found = false;
            for (int i = 0; i < t.Count; i++)
            {
                string s = t.Text(i);
                if (s.Length > 0) withText++;
                if (!found && s.Contains(needle, System.StringComparison.Ordinal))
                {
                    found = true;
                    GD.Print($"[dmsgtest] file {fileId} entry {i}: {s[..System.Math.Min(70, s.Length)]}");
                }
            }
            Check(found, $"file {fileId} contains '{needle}'");
            Check(withText > t.Count / 2, $"file {fileId} decoded text for {withText}/{t.Count} entries");
        }
        GD.Print(fails == 0 ? "[dmsgtest] PASS all checks" : $"[dmsgtest] FAIL {fails} check(s)");
        GD.Print("[dmsgtest] DONE");
    }


    private Vellichor.Dat.ZoneDialog? _zoneDialog;
    private System.Collections.Generic.List<ushort>? _buffTestIds;

    /// Drain the message-by-number queue and turn each entry into a chat line. The network layer records
    /// the number; the text only exists in the zone's dialog DAT, which lives on this side.
    private void ZoneMessageTick(XiHeadless.Game.WorldState ws)
    {
        if (ws.ZoneMessages.Count == 0) return;
        if (_zoneDialog is null)
        {
            if (_dat is null) { ws.ZoneMessages.Clear(); return; }
            _zoneDialog = new Vellichor.Dat.ZoneDialog(_dat);
        }
        while (true)
        {
            XiHeadless.Game.ZoneMessage m;
            lock (ws.ZoneMessages)
            {
                if (ws.ZoneMessages.Count == 0) break;
                m = ws.ZoneMessages.Dequeue();
            }
            string? text = m.Table switch
            {
                XiHeadless.Game.MessageTable.System => _zoneDialog.SystemText(m.MessageId, m.Params),
                XiHeadless.Game.MessageTable.Battle => _zoneDialog.BattleText(m.MessageId, m.Params),
                _ => _zoneDialog.Text(ws.ZoneId, m.MessageId, m.Params),
            };
            if (text is null)
            {
                GD.Print($"[dialog] {m.Table} message {m.MessageId} has no text");
                continue;
            }
            string speaker = m.Speaker != 0 && ws.Entities.TryGetValue(m.Speaker, out var e) ? e.Name : "";
            ws.AddChat(speaker.Length > 0 ? (byte)6 : (byte)0, speaker, text, ws.NowMs);
        }
    }

    /// End-to-end check of message-by-number (VELLICHOR_DIALOGTEST=1): builds real 0x036 and 0x02A packets,
    /// runs them through the actual parser dispatch, drains them through the actual resolver, and asserts
    /// the chat line that comes out is the exact text the server's own IDs.lua says that zone sends for
    /// that number. Both packet shapes are covered because 0x02A puts its numeric params ahead of the ids.
    private void ZoneDialogSelfTest()
    {
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[dialogtest] PASS {what}" : $"[dialogtest] FAIL {what}");
        }

        // (zone, message id, expected text) straight out of the server's scripts/zones/<Zone>/IDs.lua.
        foreach (var (zone, mes, needle, paramsFirst, nums) in new (int, int, string, bool, int[])[]
                 {
                     (230, 7415, "What kinda smart-alecky baloney is this!?", false, System.Array.Empty<int>()),
                     (230, 7393, "Trick or treat...", true, System.Array.Empty<int>()),   // same zone, 0x02A shape
                     (241, 7134, "You can't fish here.", false, System.Array.Empty<int>()),
                     (230, 6436, "Obtained 1,234 gil.", true, new[] { 1234 }),            // numeric slot filled
                     (230, 6471, "another 3 days to perform", true, new[] { 3 }),         // plural, value not 1
                     (230, 6471, "another 1 day to perform", true, new[] { 1 }),          // plural, singular form
                     (230, 6475, "The December 5 Login Campaign", true, new[] { 5, 12 }), // choice by value
                 })
        {
            var w = new XiHeadless.Game.WorldState { ZoneId = (ushort)zone };
            int before = w.ChatLog.Count;
            byte[] pkt;
            if (paramsFirst)
            {
                pkt = new byte[0x40];
                for (int k = 0; k < nums.Length && k < 4; k++)
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(new System.Span<byte>(pkt, 8 + k * 4, 4), nums[k]);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(pkt, 24, 2), (ushort)0x0111); // ActIndex
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(pkt, 26, 2), (ushort)mes);
                XiHeadless.Game.PacketParsers.Dispatch(0x02A, pkt, w);
            }
            else
            {
                pkt = new byte[0x10];
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(pkt, 8, 2), (ushort)0x0111);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(pkt, 10, 2), (ushort)mes);
                XiHeadless.Game.PacketParsers.Dispatch(0x036, pkt, w);
            }
            Check(w.ZoneMessages.Count == 1, $"zone {zone} message {mes} parsed off the wire (0x{(paramsFirst ? 0x2A : 0x36):X2})");
            ZoneMessageTick(w);
            string got = w.ChatLog.Count > before ? w.ChatLog[^1].Message : "(nothing)";
            Check(got.Contains(needle, System.StringComparison.Ordinal),
                  $"zone {zone} message {mes} resolved to '{needle}' (got '{got[..System.Math.Min(60, got.Length)]}')");
        }
        // 0x009 MESSAGE and 0x053 SYSTEMMES number into the GLOBAL table, not the zone bank. Between them
        // they are the most common thing the server says to a player (58 and 27 call sites), and neither
        // was rendered at all.
        foreach (var (op, mes, needle) in new (int, int, string)[]
                 {
                     (0x009, 117, "Event skipped"),
                     (0x009, 21, "not the party leader"),
                     (0x053, 38, "wait longer to perform"),
                 })
        {
            var w = new XiHeadless.Game.WorldState { ZoneId = 230 };
            var pkt = new byte[0x20];
            ServerPacketHeader(pkt, op);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(
                new System.Span<byte>(pkt, op == 0x053 ? 12 : 10, 2), (ushort)mes);
            XiHeadless.Game.PacketParsers.Dispatch(op, pkt, w);
            Check(w.ZoneMessages.Count == 1, $"0x{op:X3} message {mes} parsed off the wire");
            ZoneMessageTick(w);
            string got = w.ChatLog.Count > 0 ? w.ChatLog[^1].Message : "(nothing)";
            Check(got.Contains(needle, System.StringComparison.OrdinalIgnoreCase),
                  $"0x{op:X3} message {mes} resolved from the system table (got '{got[..System.Math.Min(60, got.Length)]}')");
        }

        // 0x029 and 0x02D number into a THIRD bank, the combat table, and they lay their fields out
        // differently from each other: 0x02D puts the ActIndex pair BEFORE Data/Data2 and 0x029 after.
        foreach (var (op, mes, needle) in new (int, int, string)[]
                 {
                     (0x029, 38, "skill rises"),
                     (0x02D, 75, "no effect on"),
                     (0x02D, 186, "the effect of"),
                 })
        {
            var w = new XiHeadless.Game.WorldState { ZoneId = 230 };
            var pkt = new byte[0x20];
            ServerPacketHeader(pkt, op);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(pkt, 24, 2), (ushort)mes);
            XiHeadless.Game.PacketParsers.Dispatch(op, pkt, w);
            ZoneMessageTick(w);
            string got = w.ChatLog.Count > 0 ? w.ChatLog[^1].Message : "(nothing)";
            Check(got.Contains(needle, System.StringComparison.OrdinalIgnoreCase),
                  $"0x{op:X3} message {mes} resolved from the combat table (got '{got[..System.Math.Min(60, got.Length)]}')");
        }

        // The currency field table is generated data, so the test loads it the same way the client does
        // rather than assuming a menu has been opened first.
        Vellichor.UI.Menus.GameData.Load(ProjectSettings.GlobalizePath("res://data"));

        // The player-bazaar replies (0x106-0x10A) and 0x00B logout. All six were unhandled, so a sale from
        // your own bazaar produced no line at all.
        {
            var w = new XiHeadless.Game.WorldState();
            // ItemNum is a u32, so ItemNo sits at 8 and the name at 10. Writing the fixture at 6 and 8
            // instead, which is what I did first, made the quantity read as 268,435,459 and the test still
            // passed because it only looked for the name. The fixture follows the SERVER's layout.
            var sale = new byte[30];
            ServerPacketHeader(sale, 0x10A);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(sale, 4, 4), 3);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(sale, 8, 2), 4096);
            System.Text.Encoding.ASCII.GetBytes("Lola").CopyTo(sale, 10);
            XiHeadless.Game.PacketParsers.Dispatch(0x10A, sale, w);
            Check(w.ChatLog.Count == 1 && w.ChatLog[^1].Message == "You sold 3 of item 4096 to Lola.",
                  $"0x10A announces a sale from your bazaar (got '{(w.ChatLog.Count > 0 ? w.ChatLog[^1].Message : "")}')");

            var shop = new byte[36];
            ServerPacketHeader(shop, 0x108);
            System.Text.Encoding.ASCII.GetBytes("Vaughnn").CopyTo(shop, 16);
            XiHeadless.Game.PacketParsers.Dispatch(0x108, shop, w);   // State 0 = Enter
            Check(w.BazaarShopper == "Vaughnn", $"0x108 records who is browsing (got '{w.BazaarShopper}')");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(shop, 8, 4), 1);
            XiHeadless.Game.PacketParsers.Dispatch(0x108, shop, w);   // State 1 = Exit
            Check(w.BazaarShopper == "", "0x108 Exit clears the shopper rather than leaving them there");

            var lo = new byte[12];
            ServerPacketHeader(lo, 0x00B);
            lo[4] = 4;                                                // CANCELL
            XiHeadless.Game.PacketParsers.Dispatch(0x00B, lo, w);
            Check(w.LogoutState == 4, "0x00B records the logout state the UI needs, cancel included");
        }

        // 0x083 and 0x085: the crafting guild's two lists. Same layout, different list, so one parser.
        {
            var w = new XiHeadless.Game.WorldState();
            var gl = new byte[248];
            ServerPacketHeader(gl, 0x083);
            void Row(int i, ushort item, byte count, byte max, int price)
            {
                int o = 4 + i * 8;
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(gl, o, 2), item);
                gl[o + 2] = count; gl[o + 3] = max;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(new System.Span<byte>(gl, o + 4, 4), price);
            }
            Row(0, 4096, 8, 12, 240);
            Row(1, 4128, 0, 6, 1800);
            gl[244] = 2;                                   // the row count the server sends
            XiHeadless.Game.PacketParsers.Dispatch(0x083, gl, w);
            Check(w.GuildSells.Count == 2, $"0x083 reads exactly the rows the count names (got {w.GuildSells.Count})");
            Check(w.GuildSells[0] == ((ushort)4096, (byte)8, (byte)12, 240), $"0x083 row layout (got {w.GuildSells[0]})");
            Check(w.GuildSells[1].Count == 0 && w.GuildSells[1].Max == 6, "0x083 keeps an out-of-stock row rather than dropping it");
            Check(w.GuildBuys.Count == 0, "0x083 fills the SELL list only");

            // A shorter list must replace the longer one, not leave the tail of the old one behind.
            gl[244] = 1;
            XiHeadless.Game.PacketParsers.Dispatch(0x083, gl, w);
            Check(w.GuildSells.Count == 1, "a shorter guild list replaces the previous one");

            var go = new byte[12];
            ServerPacketHeader(go, 0x086);
            go[4] = 2;
            XiHeadless.Game.PacketParsers.Dispatch(0x086, go, w);
            Check(w.GuildOpenState == 2, "0x086 records the guild holiday state");
        }

        // 0x0E0 GROUP_COMLINK: which linkshell is equipped, and from where.
        {
            var w = new XiHeadless.Game.WorldState();
            Check(w.EquippedLinkshellNum == 0, "no linkshell is assumed equipped before the server says");
            var cl = new byte[12];
            ServerPacketHeader(cl, 0x0E0);
            cl[4] = 1; cl[5] = 9; cl[6] = 0;
            XiHeadless.Game.PacketParsers.Dispatch(0x0E0, cl, w);
            Check(w.EquippedLinkshellNum == 1 && w.EquippedLinkshellSlot == 9 && w.EquippedLinkshellBag == 0,
                  $"0x0E0 records which pearl is worn (got {w.EquippedLinkshellNum}/{w.EquippedLinkshellSlot})");
        }

        // 0x0C8 GROUP_TBL, the alliance roster, and 0x110 UNITY. The alliance table is the only place the
        // party NUMBER and the leader flags appear: the 0x0DD roster covers our own party and says nothing
        // about either.
        {
            var w = new XiHeadless.Game.WorldState();
            var gt = new byte[8 + 20 * 12];
            ServerPacketHeader(gt, 0x0C8);
            void Slot(int i, uint id, ushort idx, byte flags, ushort zone)
            {
                int o = 8 + i * 12;
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(gt, o, 4), id);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(gt, o + 4, 2), idx);
                gt[o + 6] = flags;
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(gt, o + 8, 2), zone);
            }
            Slot(0, 0x100A, 0x11, 0x0C, 230);            // party 0, party leader + alliance leader
            Slot(1, 0x100B, 0x12, 0x00, 230);            // party 0, no flags
            Slot(3, 0x100C, 0x13, 0x05, 100);            // party 1, party leader
            XiHeadless.Game.PacketParsers.Dispatch(0x0C8, gt, w);
            Check(w.Alliance.Count == 3, $"0x0C8 skips the empty rows (got {w.Alliance.Count})");
            Check(w.Alliance[0].PartyLeader && w.Alliance[0].AllianceLeader && w.Alliance[0].PartyNo == 0,
                  "0x0C8 flag bits: PartyNo in the low two, then party leader, then alliance leader");
            Check(w.Alliance[2].PartyNo == 1 && w.Alliance[2].PartyLeader && !w.Alliance[2].AllianceLeader
                  && w.Alliance[2].Zone == 100, $"0x0C8 reads at the 12-byte stride (got party {w.Alliance[2].PartyNo})");

            var un = new byte[16];
            ServerPacketHeader(un, 0x110);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(un, 4, 4), 0xFF123456u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(un, 8, 2), 77);
            XiHeadless.Game.PacketParsers.Dispatch(0x110, un, w);
            Check(w.Sparks == 0x123456u, $"0x110 sparks is 24 bits, so the byte above it is not dragged in (got {w.Sparks})");
            Check(w.Deeds == 77, "0x110 deeds");
        }

        // 0x0CA INSPECT_MESSAGE, 0x03E/0x03F shop, 0x0F5/0x0F6 widescan. All four were unparsed.
        {
            var w = new XiHeadless.Game.WorldState();
            var ins = new byte[152];
            ServerPacketHeader(ins, 0x0CA);
            System.Text.Encoding.ASCII.GetBytes("Selling Kraken Club, /tell me").CopyTo(ins, 4);
            ins[127] = 0x01;                                    // BazaarFlag in bit 0
            System.Text.Encoding.ASCII.GetBytes("Vaughnn").CopyTo(ins, 128);
            XiHeadless.Game.PacketParsers.Dispatch(0x0CA, ins, w);
            Check(w.InspectMessages.TryGetValue("Vaughnn", out var im) && im.Message.StartsWith("Selling Kraken Club")
                  && im.Bazaar, $"0x0CA message and bazaar flag (got '{(w.InspectMessages.TryGetValue("Vaughnn", out var i2) ? i2.Message : "")}')");

            // A shop opening must CLEAR the previous shop: walking from one vendor to another otherwise
            // leaves the first one's stock in the list.
            w.Shop[3] = (1234, 500);
            var so = new byte[8];
            ServerPacketHeader(so, 0x03E);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(so, 4, 2), 19);
            XiHeadless.Game.PacketParsers.Dispatch(0x03E, so, w);
            Check(w.ShopListCount == 19 && w.Shop.Count == 0, "0x03E records the row count and clears the old shop");

            var sb = new byte[12];
            ServerPacketHeader(sb, 0x03F);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(sb, 4, 2), 7);
            sb[6] = 1;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(sb, 8, 4), 12);
            XiHeadless.Game.PacketParsers.Dispatch(0x03F, sb, w);
            Check(w.LastShopBuy == ((ushort)7, (byte)1, 12u), $"0x03F confirms a purchase (got {w.LastShopBuy})");

            w.WideScan[5] = new XiHeadless.Game.WorldState.WideScanMob(5, 10, 0, 1, 2, "Old");
            var tstate = new byte[8];
            ServerPacketHeader(tstate, 0x0F6);
            tstate[4] = 0x01;                                   // ListStart
            XiHeadless.Game.PacketParsers.Dispatch(0x0F6, tstate, w);
            Check(w.WideScan.Count == 0 && w.WideScanState == 1,
                  "0x0F6 ListStart clears the previous scan rather than stacking on it");

            var tpos = new byte[24];
            ServerPacketHeader(tpos, 0x0F5);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(tpos, 4, 4), 10f);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(tpos, 8, 4), -3f);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(tpos, 12, 4), 20f);
            tpos[16] = 44;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(tpos, 18, 2), 0x321);
            tpos[20] = 1;
            XiHeadless.Game.PacketParsers.Dispatch(0x0F5, tpos, w);
            Check(w.Tracked.Index == 0x321 && w.Tracked.Level == 44 && w.Tracked.Y == -3f && w.Tracked.State == 1,
                  $"0x0F5 tracks one mob, vertical in the middle field (got {w.Tracked})");
        }

        // 0x11A EMOTE_LIST and the job emote it gates. Job emotes were unsendable: the ordinary emote path
        // never wrote the Param field, and the job emote is the one emote that needs it.
        {
            var w = new XiHeadless.Game.WorldState();
            Check(w.JobEmoteUnlocked(1), "before 0x11A arrives every job emote is assumed available");
            var el = new byte[16];
            ServerPacketHeader(el, 0x11A);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(el, 4, 4), 0b101);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(el, 8, 2), 0b11);
            XiHeadless.Game.PacketParsers.Dispatch(0x11A, el, w);
            Check(w.JobEmoteUnlocked(1) && !w.JobEmoteUnlocked(2) && w.JobEmoteUnlocked(3),
                  "0x11A bit 0 is WAR, so job id 1 is bit 0");
            Check(w.ChairEmotes == 0b11, $"0x11A chair bits (got {w.ChairEmotes})");

            var je = Vellichor.Net.EntityBridge.BuildEmote(Vellichor.Net.EntityBridge.EmoteJob, 0, 0, 0, 0x1E + 3 - 1);
            Check(je[10] == 74, "the job emote is emote number 74");
            Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(new System.ReadOnlySpan<byte>(je, 12, 2)) == 0x20,
                  "Param carries 0x1E plus the job index, which the server subtracts before testing the unlock");
        }

        // 0x111 ROE_ACTIVELOG: 64 packed records of Id:12 and Count:20.
        {
            var w = new XiHeadless.Game.WorldState();
            var roe = new byte[4 + 64 * 4];
            ServerPacketHeader(roe, 0x111);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(roe, 4, 4), 2u | (47u << 12));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(roe, 12, 4), 4095u | (1048575u << 12));
            XiHeadless.Game.PacketParsers.Dispatch(0x111, roe, w);
            Check(w.RoeActive.Count == 2, $"0x111 skips empty record slots (got {w.RoeActive.Count})");
            Check(w.RoeActive.TryGetValue(2, out var rc) && rc == 47, $"0x111 unpacks Id:12 and Count:20 (got {rc})");
            Check(w.RoeActive.TryGetValue(4095, out var rc2) && rc2 == 1048575, "0x111 handles both fields at their maximum");
            // A later log REPLACES the set: an objective that dropped off must not linger on screen.
            var roe2 = new byte[4 + 64 * 4];
            ServerPacketHeader(roe2, 0x111);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(roe2, 4, 4), 5u);
            XiHeadless.Game.PacketParsers.Dispatch(0x111, roe2, w);
            Check(w.RoeActive.Count == 1 && w.RoeActive.ContainsKey(5), "a later 0x111 replaces the set rather than merging");
        }

        // 0x0D2 and 0x0D3: the treasure pool. Ten shared slots after a party kill, and neither packet was
        // parsed, so the pool was invisible and nothing could be lotted.
        {
            var w = new XiHeadless.Game.WorldState { MyId = 0x01000010u };
            var tl = new byte[28];
            ServerPacketHeader(tl, 0x0D2);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(tl, 4, 4), 3);      // qty
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(tl, 8, 4), 0xABCDu); // dropped by
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(tl, 16, 2), 4096);
            tl[20] = 2;
            XiHeadless.Game.PacketParsers.Dispatch(0x0D2, tl, w);
            Check(w.Pool[2].Item == 4096 && w.Pool[2].Qty == 3 && w.Pool[2].From == 0xABCDu,
                  $"0x0D2 fills a pool slot (got {w.Pool[2].Item} x{w.Pool[2].Qty})");
            Check(w.Pool[2].MyLot == -1 && w.Pool[2].HighLot == -1, "a fresh pool slot has no lots on it");

            var ts = new byte[44];
            ServerPacketHeader(ts, 0x0D3);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(ts, 8, 4), 0x01000010u); // us
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(ts, 14, 2), 812);        // high
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(ts, 18, 2), 812);        // ours
            ts[20] = 2;
            System.Text.Encoding.ASCII.GetBytes("Zenku").CopyTo(ts, 22);
            XiHeadless.Game.PacketParsers.Dispatch(0x0D3, ts, w);
            Check(w.Pool[2].MyLot == 812 && w.Pool[2].HighLot == 812 && w.Pool[2].HighName == "Zenku",
                  $"0x0D3 records our lot and the leader (got {w.Pool[2].MyLot}/{w.Pool[2].HighLot} {w.Pool[2].HighName})");

            // A re-listing of the SAME item must not wipe the lots already on it: the server re-sends the
            // slot as lots come in, and losing them each time would make the screen flicker back to blank.
            XiHeadless.Game.PacketParsers.Dispatch(0x0D2, tl, w);
            Check(w.Pool[2].MyLot == 812, "re-listing the same item keeps the lots recorded on it");

            var gone = new byte[28];
            ServerPacketHeader(gone, 0x0D2);
            gone[20] = 2;
            XiHeadless.Game.PacketParsers.Dispatch(0x0D2, gone, w);
            Check(w.Pool[2].Item == 0 && w.Pool[2].HighName == "", "an item id of zero empties the slot");
        }

        // 0x113 and 0x118 currencies, parsed through a table generated from the server's own headers.
        // Transcribing nearly two hundred offsets by hand would have been a hundred chances to be quietly
        // wrong, so the offsets are checked here against the two endpoints of each packet instead.
        {
            var w = new XiHeadless.Game.WorldState();
            Check(XiHeadless.Game.PacketParsers.CurrencyFields.ContainsKey("0x113")
                  && XiHeadless.Game.PacketParsers.CurrencyFields.ContainsKey("0x118"),
                  "the generated currency field table loaded");
            var cur = new byte[244];
            ServerPacketHeader(cur, 0x113);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(new System.Span<byte>(cur, 4, 4), -1500); // conquest, signed
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(cur, 16, 2), 42);  // beastmen seals
            XiHeadless.Game.PacketParsers.Dispatch(0x113, cur, w);
            Check(w.Currencies.TryGetValue("conquest_points_sandoria", out var cp) && cp == -1500,
                  $"0x113 reads a SIGNED currency (got {(w.Currencies.TryGetValue("conquest_points_sandoria", out var c2) ? c2 : 0)})");
            Check(w.Currencies.TryGetValue("beastmans_seals_stored", out var bs) && bs == 42, "0x113 reads a 16-bit currency");
            Check(!w.Currencies.ContainsKey("kindreds_seals_stored"), "a zero currency is left out rather than listed");

            var cur2 = new byte[160];
            ServerPacketHeader(cur2, 0x118);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(new System.Span<byte>(cur2, 4, 4), 99999);
            XiHeadless.Game.PacketParsers.Dispatch(0x118, cur2, w);
            Check(w.Currencies.TryGetValue("bayld", out var by) && by == 99999, "0x118 is a separate block and lands too");
        }

        // 0x0CC linkshell message of the day.
        {
            var w = new XiHeadless.Game.WorldState();
            var ls = new byte[180];
            ServerPacketHeader(ls, 0x0CC);
            ls[5] = 1 << 6;                                    // linkshell_index 1, in the top two bits
            System.Text.Encoding.ASCII.GetBytes("Raid at 8, be on time").CopyTo(ls, 8);
            System.Text.Encoding.ASCII.GetBytes("Nightfall").CopyTo(ls, 160);
            XiHeadless.Game.PacketParsers.Dispatch(0x0CC, ls, w);
            Check(w.LinkshellMessage[1] == "Raid at 8, be on time", $"0x0CC message (got '{w.LinkshellMessage[1]}')");
            Check(w.LinkshellName[1] == "Nightfall", $"0x0CC linkshell name (got '{w.LinkshellName[1]}')");
            Check(w.LinkshellMessage[0] == "", "0x0CC writes only the linkshell the packet names");
        }

        // 0x076 GROUP_EFFECTS: a party member's status effects, in the SAME split encoding as our own
        // 0x037, which is why both go through one decoder. Members[5]@4 at 48 bytes each, Bits@8 and
        // Buffs@16 within the entry.
        {
            var w = new XiHeadless.Game.WorldState();
            var ge = new byte[4 + 5 * 48];
            ServerPacketHeader(ge, 0x076);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(ge, 4, 4), 0x01000055u);
            ge[4 + 16 + 0] = 40;                       // Protect, no high bits
            ge[4 + 16 + 1] = (byte)(310 - 256);        // Fighter's Roll, needs the +256 bit
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(new System.Span<byte>(ge, 4 + 8, 8), 1UL << 2);
            // A second member in the third slot, to prove the 48-byte stride.
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(ge, 4 + 2 * 48, 4), 0x01000066u);
            ge[4 + 2 * 48 + 16] = 6;                   // Silence
            XiHeadless.Game.PacketParsers.Dispatch(0x076, ge, w);
            Check(w.PartyMembers[0x01000055u].StatusIcons[0] == 40, "0x076 member 0 low byte");
            Check(w.PartyMembers[0x01000055u].StatusIcons[1] == 310, "0x076 member 0 recombines an id past 255");
            Check(w.PartyMembers[0x01000066u].StatusIcons[0] == 6, "0x076 member 2 reads at the 48-byte stride");
            Check(w.PartyMembers.Count == 2, $"0x076 skips the empty member slots (got {w.PartyMembers.Count})");
        }

        // 0x04B in its LONG form carries one delivery-box slot. Before it was parsed the mailbox could only
        // fire commands blind, with a hard-coded "get item from slot 0", because nothing knew what was in
        // any slot. The layout closes on two independent checks: the struct's own "padding22" field name
        // puts ItemNo two bytes ahead of it, and 60 + 28 is exactly the 0x58 size the server sets.
        {
            var w = new XiHeadless.Game.WorldState();
            Check(w.DboxIn[3].Item == 0, "the box is empty before the server lists it");
            var slotPkt = new byte[0x58];
            ServerPacketHeader(slotPkt, 0x04B);
            slotPkt[4] = 0x0D; slotPkt[5] = 0; slotPkt[6] = 3;     // command, incoming box, slot 3
            slotPkt[12] = 0x01;                                    // Result: success
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(slotPkt, 16, 4), 0x07);
            System.Text.Encoding.ASCII.GetBytes("Vaughnn").CopyTo(slotPkt, 20);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(slotPkt, 48, 2), 4096);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(slotPkt, 56, 4), 7);
            XiHeadless.Game.PacketParsers.Dispatch(0x04B, slotPkt, w);
            Check(w.DboxIn[3] == ((ushort)4096, 7u, "Vaughnn", 0x07u), $"0x04B long form lists a slot (got {w.DboxIn[3]})");
            Check(w.DboxOut[3].Item == 0, "the incoming box does not write into the outgoing one");

            var cleared = new byte[0x58];
            ServerPacketHeader(cleared, 0x04B);
            cleared[4] = 0x0A; cleared[5] = 0; cleared[6] = 3; cleared[12] = 0x01;
            XiHeadless.Game.PacketParsers.Dispatch(0x04B, cleared, w);
            Check(w.DboxIn[3].Item == 0 && w.DboxIn[3].Name == "", "a slot with no item id empties that slot");
        }

        // 0x055 SCENARIOITEM: key items, sent one 512-bit table at a time with the table index in the
        // packet, so an id is table * 512 + bit. Both lists are kept because a few quests check whether you
        // have EXAMINED a key item, which is not the same as holding it.
        {
            var w = new XiHeadless.Game.WorldState();
            Check(!w.HasKeyItem(1), "no key items before the packet arrives");
            var ki = new byte[140];
            ServerPacketHeader(ki, 0x055);
            ki[4 + (5 >> 3)] |= 1 << (5 & 7);          // held: id 5 in table 0
            ki[68 + (5 >> 3)] |= 1 << (5 & 7);         // and examined
            ki[4 + (9 >> 3)] |= 1 << (9 & 7);          // held but not examined
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(ki, 132, 2), 0);
            XiHeadless.Game.PacketParsers.Dispatch(0x055, ki, w);
            Check(w.HasKeyItem(5) && w.SeenKeyItem(5), "0x055 table 0 held and examined");
            Check(w.HasKeyItem(9) && !w.SeenKeyItem(9), "0x055 holding is not the same as having examined");
            Check(!w.HasKeyItem(6), "0x055 does not set neighbouring bits");

            var ki2 = new byte[140];
            ServerPacketHeader(ki2, 0x055);
            ki2[4] |= 1;                                // bit 0 of table 3 = key item id 1536
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(ki2, 132, 2), 3);
            XiHeadless.Game.PacketParsers.Dispatch(0x055, ki2, w);
            Check(w.HasKeyItem(3 * 512) && w.HasKeyItem(5), "0x055 a second table does not clobber the first");
        }

        // 0x052 EVENTUCOFF: the AUTHORITATIVE end of an event. Until it was parsed the client only knew it
        // had SENT an escape, not that the server had accepted one, so a refused escape left it believing
        // it was free while the server still held it.
        {
            var w = new XiHeadless.Game.WorldState { EventActive = true, EventId = 503, EventNpcId = 0x1234 };
            var pending = new byte[12];
            ServerPacketHeader(pending, 0x052);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(pending, 4, 4), 1);
            XiHeadless.Game.PacketParsers.Dispatch(0x052, pending, w);
            Check(w.EventActive, "0x052 mode 1 is receive-pending and does NOT end the event");
            var cancel2 = new byte[12];
            ServerPacketHeader(cancel2, 0x052);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(cancel2, 4, 4), 2);
            XiHeadless.Game.PacketParsers.Dispatch(0x052, cancel2, w);
            Check(!w.EventActive && w.EventId == 0 && w.EventNpcId == 0, "0x052 mode 2 releases the event and clears it");
        }

        // 0x05F MUSIC: one of the eight slots changing mid-session, which is how battle music starts.
        {
            var w = new XiHeadless.Game.WorldState();
            var mu = new byte[12];
            ServerPacketHeader(mu, 0x05F);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(mu, 4, 2), 2);   // CombatSolo
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(mu, 6, 2), 114);
            XiHeadless.Game.PacketParsers.Dispatch(0x05F, mu, w);
            Check(w.ZoneMusic[2] == 114 && w.ZoneMusic[0] == 0, $"0x05F sets one slot only (got {w.ZoneMusic[2]})");
            Check(w.ZoneMusic.Length == 8, "there are eight music slots, not the five the zone-in carries");
        }

        // 0x0F9 RES and 0x058 ASSIST, plus the action-category constants they share with the death menu.
        {
            var w = new XiHeadless.Game.WorldState();
            Check(w.ResOffer == -1, "no raise offer before the packet arrives");
            var res = new byte[16];
            ServerPacketHeader(res, 0x0F9);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(res, 4, 4), 0x01000042u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(res, 10, 2), 1); // Raise
            XiHeadless.Game.PacketParsers.Dispatch(0x0F9, res, w);
            Check(w.ResOffer == 1 && w.ResOfferFrom == 0x01000042u, $"0x0F9 records a raise offer (got {w.ResOffer})");

            var asst = new byte[16];
            ServerPacketHeader(asst, 0x058);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(asst, 8, 4), 0x01000099u);
            XiHeadless.Game.PacketParsers.Dispatch(0x058, asst, w);
            Check(w.CurrentTargetId == 0x01000099u, $"0x058 adopts the assisted player's target (got 0x{w.CurrentTargetId:X})");

            // The Tractor reply category was 0x0C, which the server routes to assistTarget, so answering a
            // Tractor asked it to assist instead. The server's ACTIONID enum puts TractorMenu at 0x13.
            var tractor = Vellichor.Net.EntityBridge.BuildActionForTest(0x13, 0x01000001u, 0x0042, 0);
            Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(
                      new System.ReadOnlySpan<byte>(tractor, 10, 2)) == 0x13,
                  "Tractor replies on category 0x13, not 0x0C which is Assist");
        }

        // Player-to-player trade: four inbound packets, none of which were handled, so a trade request from
        // another player was invisible and a trade could not be completed at all.
        {
            var w = new XiHeadless.Game.WorldState();
            var req = new byte[12];
            ServerPacketHeader(req, 0x021);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(req, 4, 4), 0x01000077u);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(req, 8, 2), 0x0123);
            XiHeadless.Game.PacketParsers.Dispatch(0x021, req, w);
            Check(w.TradeRequested && w.TradePartnerId == 0x01000077u, "0x021 records who asked to trade");

            var res = new byte[16];
            ServerPacketHeader(res, 0x022);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(res, 4, 4), 0x01000077u);
            XiHeadless.Game.PacketParsers.Dispatch(0x022, res, w);      // Kind 0 = Start
            Check(w.TradeOpen && !w.TradeRequested, "0x022 Start opens the window and clears the request");

            var their = new byte[16];
            ServerPacketHeader(their, 0x023);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(their, 4, 4), 12);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(their, 8, 2), 99);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(their, 10, 2), 4096);
            their[13] = 2;
            XiHeadless.Game.PacketParsers.Dispatch(0x023, their, w);
            Check(w.TradeTheirs[2] == ((ushort)4096, 12u) && w.TradeCounter == 99,
                  $"0x023 records their offer by trade slot (got {w.TradeTheirs[2]})");

            var make = new byte[16];
            ServerPacketHeader(make, 0x022);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(make, 8, 4), 2);   // Kind 2 = Make
            XiHeadless.Game.PacketParsers.Dispatch(0x022, make, w);
            Check(w.TradePartnerConfirmed, "0x022 Make marks the partner as having accepted");

            var cancel = new byte[16];
            ServerPacketHeader(cancel, 0x022);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(cancel, 8, 4), 1); // Kind 1 = Cancell
            XiHeadless.Game.PacketParsers.Dispatch(0x022, cancel, w);
            Check(!w.TradeOpen && w.TradePartnerId == 0 && w.TradeTheirs[2].Item == 0,
                  "0x022 Cancell clears the whole trade, offers included");
        }

        // 0x051 GRAP_LIST: the local character's appearance after a gear change. Without it the model kept
        // whatever it wore at zone-in regardless of what was equipped.
        {
            var w = new XiHeadless.Game.WorldState();
            var gl = new byte[24];
            ServerPacketHeader(gl, 0x051);
            void G(int i, ushort v) => System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(
                new System.Span<byte>(gl, 4 + i * 2, 2), v);
            G(0, (ushort)((3 << 8) | 7));                 // race 3, face 7
            for (int i = 1; i <= 8; i++) G(i, (ushort)((i << 12) | (0x100 + i)));
            XiHeadless.Game.PacketParsers.Dispatch(0x051, gl, w);
            Check(w.MyLook.Known && w.MyLook.Race == 3 && w.MyLook.Face == 7,
                  $"0x051 race/face (got race {w.MyLook.Race} face {w.MyLook.Face})");
            Check(w.MyLook.Head == 0x101 && w.MyLook.Main == 0x106 && w.MyLook.Ranged == 0x108,
                  $"0x051 strips the slot tag from each gear id (head 0x{w.MyLook.Head:X} main 0x{w.MyLook.Main:X})");

            // A packet whose tags are absent must be REJECTED, not decoded as a face: that is what makes it
            // safe to scan the zone-in packet for this table rather than trusting a fixed offset.
            var w2 = new XiHeadless.Game.WorldState();
            var junk = new byte[24];
            ServerPacketHeader(junk, 0x051);
            XiHeadless.Game.PacketParsers.Dispatch(0x051, junk, w2);
            Check(!w2.MyLook.Known, "0x051 with no slot tags is rejected rather than decoded");
        }

        // 0x0AC COMMAND_DATA: four bitmaps of what the character knows. The menus prefer this over guessing
        // from job and level, so the bit layout has to be right or the ability list silently empties.
        {
            var w = new XiHeadless.Game.WorldState();
            Check(w.KnownAbilityBits.Length == 0, "no command bitmap before the packet arrives");
            var cd = new byte[196 + 32 + 4];
            ServerPacketHeader(cd, 0x0AC);
            cd[4 + (16 >> 3)] |= 1 << (16 & 7);          // weapon skill 16
            cd[68 + (31 >> 3)] |= 1 << (31 & 7);         // ability 31 (Berserk)
            cd[68 + (152 >> 3)] |= 1 << (152 & 7);       // ability 152 (Formless Strikes)
            cd[196 + (5 >> 3)] |= 1 << (5 & 7);          // trait 5
            XiHeadless.Game.PacketParsers.Dispatch(0x0AC, cd, w);
            Check(w.KnowsWeaponSkill(16) && !w.KnowsWeaponSkill(17), "0x0AC weapon skill bitmap at 4");
            Check(w.KnowsAbility(31) && w.KnowsAbility(152) && !w.KnowsAbility(32), "0x0AC ability bitmap at 68");
            Check(w.KnowsTrait(5) && !w.KnowsTrait(6), "0x0AC trait bitmap at 196");
            Check(!w.KnowsAbility(16), "0x0AC does not bleed the weapon-skill block into the ability block");
        }

        // 0x01C ITEM_MAX and 0x01D ITEM_SAME: bag capacities and the end of an inventory listing.
        {
            var w = new XiHeadless.Game.WorldState();
            var mx = new byte[36 + 18 * 2];
            ServerPacketHeader(mx, 0x01C);
            mx[4] = 30;                                                   // the byte table the PS2 used
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(mx, 36, 2), 80);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(mx, 36 + 2, 2), 0);
            XiHeadless.Game.PacketParsers.Dispatch(0x01C, mx, w);
            Check(w.BagMax[0] == 80, $"0x01C prefers the 16-bit capacity table (got {w.BagMax[0]})");
            Check(w.BagMax[1] == 0, $"0x01C leaves an unset container at zero (got {w.BagMax[1]})");
            Check(!w.InventoryReady, "inventory is not ready before the server says so");
            var same = new byte[12];
            ServerPacketHeader(same, 0x01D);
            XiHeadless.Game.PacketParsers.Dispatch(0x01D, same, w);
            Check(w.InventoryReady, "0x01D marks the inventory listing finished");
        }

        GD.Print(fails == 0 ? "[dialogtest] PASS all checks" : $"[dialogtest] FAIL {fails} check(s)");
        GD.Print("[dialogtest] DONE");
    }

    /// Status-icon check (VELLICHOR_BUFFTEST=<comma separated status ids>). Decodes the sheet, reports how
    /// many of the requested ids resolved to a real icon, and pushes the ids into the offline world state so
    /// a screenshot run shows the actual bar. Names the ones that did not resolve, because a silent miss
    /// here looks identical to a working bar with fewer effects.
    private void BuffIconSelfTest(string idList)
    {
        if (_dat is null) { GD.Print("[bufftest] FAIL no DAT archive"); return; }
        var sheet = Vellichor.Dat.StatusIcons.LoadSheet(_dat);
        GD.Print($"[bufftest] sheet decoded {sheet.Count} distinct icons out of {System.Linq.Enumerable.Count(System.Linq.Enumerable.Distinct(Vellichor.Dat.StatusIcons.All.Values))} the table asks for");
        var ids = new System.Collections.Generic.List<ushort>();
        foreach (string tok in idList.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
            if (ushort.TryParse(tok.Trim(), out ushort b)) ids.Add(b);
        // A failure is a mapped effect whose icon did not come out of the sheet. An effect the table does
        // not map is a coverage gap, not a failure: the status bar falls back to its name on purpose.
        int ok = 0, unmapped = 0, broken = 0;
        foreach (ushort id in ids)
        {
            string? n = Vellichor.Dat.StatusIcons.IconNameFor(id);
            if (n is null) { unmapped++; GD.Print($"[bufftest] status {id} is not in the icon table, falls back to its name"); continue; }
            if (sheet.ContainsKey(n)) { ok++; continue; }
            broken++;
            GD.Print($"[bufftest] FAIL status {id} maps to icon '{n}' but that chunk is not in the sheet");
        }
        _buffTestIds = ids;   // the offline world state does not exist yet at _Ready; applied once it does
        GD.Print($"[bufftest] {ok}/{ids.Count} requested effects drew an icon, {unmapped} fell back to a name, {broken} broken");
        GD.Print(broken == 0 ? "[bufftest] PASS every mapped effect resolved to a real icon" : $"[bufftest] FAIL {broken} mapped effect(s) have no icon in the sheet");
        GD.Print("[bufftest] DONE");
    }

    /// Dump one IMG chunk out of a DAT as a PNG (VELLICHOR_IMGDUMP=<fileId>:<chunkName>:<out.png>, or
    /// <fileId>:? to list the chunk names). Sheet work needs eyes on the actual pixels, and a PNG on disk
    /// beats describing a texture in prose.
    private void ImgDump(string spec)
    {
        var parts = spec.Split(':');
        if (parts.Length < 2 || !int.TryParse(parts[0], out int fileId)) { GD.Print("[imgdump] need <fileId>:<name>[:<out.png>]"); return; }
        byte[] raw;
        try { raw = _dat!.ReadFileId(fileId) ?? System.Array.Empty<byte>(); }
        catch (System.Exception e) { GD.Print($"[imgdump] file {fileId}: {e.GetType().Name}"); return; }
        foreach (var c in Vellichor.Dat.ChunkReader.Walk(raw))
        {
            if (c.Type != 32 || c.PayloadLength < 64) continue;
            var payload = raw[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)];
            var img = Vellichor.Dat.ImgDecoder.Decode(payload);
            if (img is null) continue;
            if (parts[1] == "?") { GD.Print($"[imgdump] {img.Id} {img.Width}x{img.Height}"); continue; }
            if (!img.Id.Contains(parts[1], System.StringComparison.OrdinalIgnoreCase)) continue;
            string outPath = parts.Length > 2 ? parts[2] : $"/tmp/{parts[1]}.png";
            var im = Image.CreateFromData(img.Width, img.Height, false, Image.Format.Rgba8, img.Rgba);
            im.SavePng(outPath);
            GD.Print($"[imgdump] {img.Id} {img.Width}x{img.Height} -> {outPath}");
        }
        GD.Print("[imgdump] DONE");
    }

    /// Event field placement check (VELLICHOR_EVTFIELDS=1). The event id does NOT travel in the field called
    /// EventNum: the server puts the zone there and the id in EventPara, and it validates the reply against
    /// EventPara. Getting that backwards is silent, because the rejection happens in packet validation and
    /// never reaches the zone script, so the only symptom is a character stuck in an event forever. This
    /// runs both event starts through the real parser and reads the escape packet back field by field.
    private void EventFieldSelfTest()
    {
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[evtfields] PASS {what}" : $"[evtfields] FAIL {what}");
        }
        static void U16(byte[] b, int off, ushort v) =>
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(b, off, 2), v);
        static ushort R16(byte[] b, int off) =>
            System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(new System.ReadOnlySpan<byte>(b, off, 2));

        // 0x032 EVENT: UniqueNo@4, ActIndex@8, EventNum(zone)@10, EventPara(id)@12, Mode@14.
        var w = new XiHeadless.Game.WorldState();
        var ev = new byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(ev, 4, 4), 0x01700123u);
        U16(ev, 8, 0x0111); U16(ev, 10, 230); U16(ev, 12, 503);
        XiHeadless.Game.PacketParsers.Dispatch(0x032, ev, w);
        Check(w.EventId == 503, $"0x032 event id read from EventPara, not the zone in EventNum (got {w.EventId})");
        Check(w.EventNpcIndex == 0x0111, $"0x032 npc index (got 0x{w.EventNpcIndex:X})");

        // 0x034 EVENTNUM: num[8] come first, so ActIndex@40, EventNum@42, EventPara@44.
        var w2 = new XiHeadless.Game.WorldState();
        var evn = new byte[52];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(evn, 4, 4), 0x01700123u);
        U16(evn, 40, 0x0222); U16(evn, 42, 241); U16(evn, 44, 367);
        XiHeadless.Game.PacketParsers.Dispatch(0x034, evn, w2);
        Check(w2.EventId == 367, $"0x034 event id read from EventPara past the number block (got {w2.EventId})");

        // 0x05B EVENTEND: the reply the server validates against.
        var end = Vellichor.Net.EntityBridge.BuildEventEnd(0x01700123u, 0x0111, 503, mode: 1, endPara: 3);
        Check(end.Length == 20, $"0x05B is 20 bytes (got {end.Length})");
        Check(R16(end, 18) == 503, $"0x05B event id in EventPara@18 (got {R16(end, 18)})");
        Check(R16(end, 16) == 0, $"0x05B EventNum@16 left zero (got {R16(end, 16)})");
        Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(new System.ReadOnlySpan<byte>(end, 8, 4)) == 3,
              "0x05B chosen option in EndPara@8");
        Check(R16(end, 12) == 0x0111, "0x05B npc index in ActIndex@12");
        Check(R16(end, 14) == 1, "0x05B mode 1 is the mid-event option reply");

        GD.Print(fails == 0 ? "[evtfields] PASS all checks" : $"[evtfields] FAIL {fails} check(s)");
        GD.Print("[evtfields] DONE");
    }

    /// Axis-convention guard (VELLICHOR_AXISTEST=1). The server writes the character's position at the same
    /// three offsets in the zone-in packet and in an entity update (x@12, loc.p.y@16, loc.p.z@20), but the
    /// two parsers land them in DIFFERENT WorldState fields: an entity gets Y from 16 and Z from 20, the
    /// self gets Z from 16 and Y from 20. The conversion to Godot compensates, and the outbound position
    /// packet compensates again in the other direction, so the whole thing works and has been traced live.
    /// It is also exactly the sort of arrangement that breaks the moment someone tidies one of the three
    /// halves. This pins it: the same wire bytes, read as the self and as an entity, must arrive at the
    /// same point in the world, and a Godot point pushed back out through the outbound convention must
    /// return to itself.
    private void AxisSelfTest()
    {
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[axistest] PASS {what}" : $"[axistest] FAIL {what}");
        }
        const float wx = 123.5f, wVert = -7.25f, wHorizZ = -48.75f;   // x@12, loc.p.y@16, loc.p.z@20

        var w = new XiHeadless.Game.WorldState();
        var login = new byte[0x70];
        ServerPacketHeader(login, 0x00A);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(login, 4, 4), 0x01000009u);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(login, 12, 4), wx);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(login, 16, 4), wVert);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(login, 20, 4), wHorizZ);
        XiHeadless.Game.PacketParsers.Dispatch(0x00A, login, w);

        var ent = new byte[0x34];
        ServerPacketHeader(ent, 0x00E);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(ent, 4, 4), 0x0100000Au);
        ent[0x0A] = 0x01;                                              // UPDATE_POS
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(ent, 0x0C, 4), wx);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(ent, 0x10, 4), wVert);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(ent, 0x14, 4), wHorizZ);
        XiHeadless.Game.PacketParsers.Dispatch(0x00E, ent, w);
        var e = w.Entities[0x0100000Au];

        Vector3 selfGodot = SelfToGodot(w);
        var entGodot = new Vector3(-e.X, Vellichor.Render.EntityRenderer.YSign * e.Y, e.Z);
        Check(selfGodot.IsEqualApprox(entGodot),
              $"self and entity at the same wire position land together (self {selfGodot}, entity {entGodot})");

        // 0x065 WPOS2, the server MOVING something. Its axis fields are straight (loc.p.x, loc.p.y,
        // loc.p.z in order), so the VERTICAL is the middle one, and the self and entity branches have to
        // store it differently for the same reason the two position parsers do. Same wire values through
        // both branches must land at the same point in the world.
        {
            var ww = new XiHeadless.Game.WorldState { MyId = 0x01000001u };
            ww.Entities[0x01000002u] = new XiHeadless.Game.Entity { Id = 0x01000002u };
            byte[] Warp(uint who)
            {
                var q = new byte[28];
                ServerPacketHeader(q, 0x065);
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(q, 4, 4), wx);
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(q, 8, 4), wVert);
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(q, 12, 4), wHorizZ);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(q, 16, 4), who);
                return q;
            }
            XiHeadless.Game.PacketParsers.Dispatch(0x065, Warp(0x01000001u), ww);
            XiHeadless.Game.PacketParsers.Dispatch(0x065, Warp(0x01000002u), ww);
            var e2 = ww.Entities[0x01000002u];
            var selfW = SelfToGodot(ww);
            var entW = new Vector3(-e2.X, Vellichor.Render.EntityRenderer.YSign * e2.Y, e2.Z);
            Check(selfW.IsEqualApprox(entW),
                  $"0x065 warps the self and an entity to the same place (self {selfW}, entity {entW})");
            Check(selfW.IsEqualApprox(new Vector3(-wx, Vellichor.Render.EntityRenderer.YSign * wVert, wHorizZ)),
                  $"0x065 puts the vertical in the middle field (got {selfW})");
        }

        // The full loop, which is the only round trip that means anything: GodotToSelf fills the OUTBOUND
        // convention, BuildPos puts those fields on the wire as loc.p.x@4, loc.p.y@8, loc.p.z@12, the server
        // stores them, and the next zone-in sends them back at x@12, loc.p.y@16, loc.p.z@20. SelfToGodot
        // must then return the point we started from. GodotToSelf and SelfToGodot are NOT inverses on their
        // own, deliberately, so testing them as a pair would be testing the wrong thing.
        var w2 = new XiHeadless.Game.WorldState();
        GodotToSelf(selfGodot, w2);
        float outX = w2.X, outVert = w2.Y, outHorizZ = w2.Z;   // exactly what BuildPos writes to @4, @8, @12
        var w3 = new XiHeadless.Game.WorldState();
        var relogin = new byte[0x70];
        ServerPacketHeader(relogin, 0x00A);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(relogin, 4, 4), 0x01000009u);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(relogin, 12, 4), outX);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(relogin, 16, 4), outVert);
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(new System.Span<byte>(relogin, 20, 4), outHorizZ);
        XiHeadless.Game.PacketParsers.Dispatch(0x00A, relogin, w3);
        Check(SelfToGodot(w3).IsEqualApprox(selfGodot),
              $"a Godot point sent out and read back from a zone-in returns to itself (got {SelfToGodot(w3)})");

        GD.Print(fails == 0 ? "[axistest] PASS all checks" : $"[axistest] FAIL {fails} check(s)");
        GD.Print("[axistest] DONE");
    }

    /// Zone lighting check (VELLICHOR_LIGHTTEST=<zone id>). Prints the zone's own per-hour sky table and
    /// asserts it tells the right story, because a plausible-looking colour table that is actually being
    /// read at the wrong offsets would still print plausible-looking colours. The assertions are the things
    /// only a REAL table can satisfy: the sun is pure black at midnight and not at noon, dawn is warmer
    /// than noon, and the noon zenith is bluer than it is red.
    private void ZoneLightSelfTest(string zoneArg)
    {
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[lighttest] PASS {what}" : $"[lighttest] FAIL {what}");
        }
        if (!int.TryParse(zoneArg, out int zoneId)) { GD.Print("[lighttest] need a zone id"); return; }
        string? full = _dat?.ResolveFileId(Vellichor.Render.ZoneCatalog.FileIdFor(zoneId));
        if (full is null || !System.IO.File.Exists(full)) { GD.Print($"[lighttest] zone {zoneId} has no DAT"); return; }

        var keys = Vellichor.Dat.ZoneLighting.Decode(System.IO.File.ReadAllBytes(full));
        GD.Print($"[lighttest] zone {zoneId} ({Vellichor.Render.ZoneCatalog.NameFor(zoneId) ?? "?"}) has {keys.Count} keys");
        foreach (var k in keys)
            GD.Print($"[lighttest]   {k.Minutes / 60:00}:{k.Minutes % 60:00} sun={k.Sun} amb={k.Ambient} " +
                     $"fog={k.Fog} far={k.FogFar:0} horizon={k.Horizon} zenith={k.Zenith}");
        Check(keys.Count >= 4, $"the zone carries a usable table ({keys.Count} keys)");
        if (keys.Count == 0) { GD.Print("[lighttest] DONE"); return; }

        var midnight = Vellichor.Dat.ZoneLighting.At(keys, 0f);
        var noon = Vellichor.Dat.ZoneLighting.At(keys, 12f);
        var dawn = Vellichor.Dat.ZoneLighting.At(keys, 6f);
        Check(midnight.Sun is { R: 0, G: 0, B: 0 }, $"the sun is black at midnight (got {midnight.Sun})");
        Check(noon.Sun.R > 150 && noon.Sun.G > 150, $"the sun is bright at noon (got {noon.Sun})");
        Check(dawn.Fog.R > dawn.Fog.B, $"dawn fog is warm, red over blue (got {dawn.Fog})");
        Check(noon.Zenith.B > noon.Zenith.R, $"the noon zenith is blue (got {noon.Zenith})");
        Check(noon.Horizon.B > midnight.Horizon.B, $"the horizon is brighter at noon than at midnight ({noon.Horizon} vs {midnight.Horizon})");

        // Blending has to wrap through midnight rather than clamping to the last key of the day.
        var late = Vellichor.Dat.ZoneLighting.At(keys, 23f);
        Check(late.Minutes == 23 * 60, "23:00 resolves rather than falling over the end of the table");

        GD.Print(fails == 0 ? "[lighttest] PASS all checks" : $"[lighttest] FAIL {fails} check(s)");
        GD.Print("[lighttest] DONE");
    }

    /// The 4-byte sub-packet header for a SERVER packet built by a self test. Deliberately not
    /// SubPacket.WriteHeader: that helper marks a packet this client SENDS, and tools/packet-offset-audit.py
    /// reads every call to it as an outgoing builder to check against the server's c2s layouts. A test
    /// fixture for an INBOUND packet is neither, and calling the same helper made the audit report the
    /// fixture's own offsets as client bugs.
    private static void ServerPacketHeader(byte[] p, int id) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(
            new System.Span<byte>(p, 0, 2), (ushort)(id | ((p.Length / 4) << 9)));

    /// PC vs NPC field placement (VELLICHOR_PCFIELDS=1). GP_SERV_CHAR_PC (0x00D) carries PC-only fields
    /// between the claim target and the model, so a player's appearance sits at 0x48 while an NPC's sits at
    /// 0x30. Reading a PC at 0x30 picks up its costume id and custom properties as race, face and gear, and
    /// nothing offline would show it: the local player is built from other packets and a live session has
    /// never had a second player in it. This builds both packets to the server's own layout and checks that
    /// each one is read where it actually lives.
    private void PcFieldSelfTest()
    {
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[pcfields] PASS {what}" : $"[pcfields] FAIL {what}");
        }
        static void U16(byte[] b, int off, ushort v) =>
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(new System.Span<byte>(b, off, 2), v);

        // 0x00D: GrapIDTbl[9]@0x48 (face, race, then eight gear ids), name[16]@0x5A.
        var w = new XiHeadless.Game.WorldState();
        var pc = new byte[0x6A];
        ServerPacketHeader(pc, 0x00D);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(pc, 4, 4), 0x01000001u);
        U16(pc, 8, 0x0042);
        pc[0x0A] = 0x08 | 0x10;                        // UPDATE_NAME | UPDATE_LOOK
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            new System.Span<byte>(pc, 0x20, 4), 1u << 9);   // Flags1.GraphSize = 1 (equipped)
        U16(pc, 0x30, 1234);                            // CostumeId: must NOT be read as the model type
        pc[0x48] = 7; pc[0x49] = 3;                     // face 7, race 3
        U16(pc, 0x4A, 0x1000); U16(pc, 0x54, 0x2000);   // head, main
        System.Text.Encoding.ASCII.GetBytes("Zzthenenfen").CopyTo(pc, 0x5A);
        XiHeadless.Game.PacketParsers.Dispatch(0x00D, pc, w);
        var e = w.Entities[0x01000001u];
        Check(e.Name == "Zzthenenfen", $"PC name at 0x5A (got '{e.Name}')");
        Check(e.Look.Race == 3 && e.Look.Face == 7, $"PC race/face at 0x48 (got race {e.Look.Race} face {e.Look.Face})");
        Check(e.Look.Head == 0x1000 && e.Look.Main == 0x2000, $"PC gear at 0x4A onward (head 0x{e.Look.Head:X} main 0x{e.Look.Main:X})");
        Check(e.Look.Type == 1, $"PC model type from Flags1.GraphSize (got {e.Look.Type})");

        // 0x00E, the same fields at the NPC offsets, to prove the split did not break the other side.
        var npc = new byte[0x44];
        ServerPacketHeader(npc, 0x00E);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(npc, 4, 4), 0x01000002u);
        npc[0x0A] = 0x08 | 0x10;
        U16(npc, 0x30, 1);                              // look.size = MODEL_EQUIPPED
        npc[0x32] = 5; npc[0x33] = 2;                   // face 5, race 2
        U16(npc, 0x34, 0x3000);
        System.Text.Encoding.ASCII.GetBytes("Oston").CopyTo(npc, 0x34 + 0);
        XiHeadless.Game.PacketParsers.Dispatch(0x00E, npc, w);
        var n = w.Entities[0x01000002u];
        Check(n.Look.Race == 2 && n.Look.Face == 5, $"NPC race/face still at 0x32 (got race {n.Look.Race} face {n.Look.Face})");

        // 0x037 CHAR_STATUS: BufStatus[32]@0x04 holds only the LOW BYTE of each effect id, and
        // BufStatusBits@0x4C adds two bits per slot (bit 2i = +256, bit 2i+1 = +512). Without them every
        // effect from 256 up decodes as a different effect: Fighter's Roll (310) would read as 54,
        // Meikyo Shisui. The 0x4C offset is pinned by the server's own ref<uint8>(0x5C) = 0x7B wardrobe
        // write, which lands in Flags6 exactly where this layout puts it.
        var w3 = new XiHeadless.Game.WorldState { MyId = 0x01000003u };
        var st = new byte[0x60];
        ServerPacketHeader(st, 0x037);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(st, 0x24, 4), 0x01000003u);
        st[4] = 40;                       // slot 0: Protect, no high bits
        st[5] = (byte)(310 - 256);        // slot 1: Fighter's Roll, needs the +256 bit
        st[6] = (byte)(600 - 512);        // slot 2: an id past 512, needs the +512 bit
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(
            new System.Span<byte>(st, 0x4C, 8), (1UL << 2) | (1UL << 5));   // slot 1 low bit, slot 2 high bit
        XiHeadless.Game.PacketParsers.Dispatch(0x037, st, w3);
        Check(w3.StatusIcons[0] == 40, $"0x037 slot 0 with no high bits (got {w3.StatusIcons[0]})");
        Check(w3.StatusIcons[1] == 310, $"0x037 slot 1 recombined to 310 (got {w3.StatusIcons[1]})");
        Check(w3.StatusIcons[2] == 600, $"0x037 slot 2 recombined to 600 (got {w3.StatusIcons[2]})");

        // 0x063 MISCDATA type 0x09 STATUS_ICONS: the modern buff list. Full-width ids at 8 and an expiry
        // per slot at 72, which is the only place a buff DURATION is sent. The expiry is (seconds left plus
        // the server's Vana'diel timestamp) times 60, and that timestamp is just unix time minus a fixed
        // epoch, so the client recovers the remaining seconds with the same subtraction.
        var w4 = new XiHeadless.Game.WorldState();
        var mi = new byte[72 + 32 * 4];
        ServerPacketHeader(mi, 0x063);
        U16(mi, 4, 0x09);
        U16(mi, 8, 40);                               // slot 0: Protect
        U16(mi, 10, 310);                             // slot 1: Fighter's Roll, no recombination needed
        U16(mi, 12, 0x00FF);                          // slot 2: empty
        long vanaNow = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - XiHeadless.Game.WorldState.VanadielEpochUnix;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            new System.Span<byte>(mi, 72, 4), (uint)((vanaNow + 180) * 60));      // 3 minutes left
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            new System.Span<byte>(mi, 76, 4), 0x7FFFFFFF);                        // no timer
        XiHeadless.Game.PacketParsers.Dispatch(0x063, mi, w4);
        Check(w4.StatusIcons[0] == 40 && w4.StatusIcons[1] == 310, $"0x063/09 full-width ids (got {w4.StatusIcons[0]}, {w4.StatusIcons[1]})");
        Check(w4.StatusIcons[2] == 255, $"0x063/09 empty slot reads as 255 (got {w4.StatusIcons[2]})");
        int secs = w4.StatusSecondsLeft(0);
        Check(secs is > 170 and <= 180, $"0x063/09 expiry decodes to about 180s left (got {secs})");
        Check(w4.StatusSecondsLeft(1) == -1, $"0x063/09 no-timer effect reports no countdown (got {w4.StatusSecondsLeft(1)})");

        // 0x0DD GROUP_LIST and 0x0DF GROUP_ATTR describe the same party member with different layouts,
        // because 0x0DD has a four-byte GAttr and a 16-byte Name that 0x0DF does not. The jobs land at 34
        // in one and 32 in the other, and only 0x0DD carries the name. Both were being ignored, which is
        // why an out-of-zone member showed as "Member 3E7" with no job.
        var w5 = new XiHeadless.Game.WorldState { MyId = 0x01000005u };
        var dd = new byte[0x38];
        ServerPacketHeader(dd, 0x0DD);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(dd, 4, 4), 0x01000006u);
        dd[29] = 88; dd[30] = 42;                     // Hpp, Mpp
        dd[34] = 1; dd[35] = 75; dd[36] = 13; dd[37] = 37;   // WAR75 / NIN37
        System.Text.Encoding.ASCII.GetBytes("Zenku").CopyTo(dd, 40);
        XiHeadless.Game.PacketParsers.Dispatch(0x0DD, dd, w5);
        var pm = w5.PartyMembers[0x01000006u];
        Check(pm.Name == "Zenku", $"0x0DD party member name at 40 (got '{pm.Name}')");
        Check(pm.MainJob == 1 && pm.MainJobLevel == 75 && pm.SubJob == 13 && pm.SubJobLevel == 37,
              $"0x0DD jobs at 34 (got {pm.MainJob}/{pm.MainJobLevel} sub {pm.SubJob}/{pm.SubJobLevel})");
        Check(pm.Hpp == 88 && pm.Mpp == 42, $"0x0DD vitals still at 29 (got {pm.Hpp}/{pm.Mpp})");

        var df = new byte[0x28];
        ServerPacketHeader(df, 0x0DF);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(new System.Span<byte>(df, 4, 4), 0x01000006u);
        df[22] = 55; df[23] = 60;                     // Hpp, Mpp at the 0x0DF offsets
        df[32] = 5; df[33] = 70; df[34] = 1; df[35] = 35;   // BLM70 / WAR35
        XiHeadless.Game.PacketParsers.Dispatch(0x0DF, df, w5);
        Check(pm.MainJob == 5 && pm.MainJobLevel == 70, $"0x0DF jobs at 32 (got {pm.MainJob}/{pm.MainJobLevel})");
        Check(pm.Name == "Zenku", "0x0DF leaves the name alone rather than blanking it");
        Check(pm.Hpp == 55 && pm.Mpp == 60, $"0x0DF vitals at 22 (got {pm.Hpp}/{pm.Mpp})");

        // 0x04B PBX_RESULT: the server answers a FAILED delivery action too, with Result@12 set to an
        // error message id instead of 0x01. Treating every reply as an ack confirmed sends that never
        // happened.
        var w6 = new XiHeadless.Game.WorldState();
        var okBox = new byte[20];
        ServerPacketHeader(okBox, 0x04B);
        okBox[4] = 0x05; okBox[6] = 2; okBox[12] = 0x01;          // command 5, slot 2, success
        XiHeadless.Game.PacketParsers.Dispatch(0x04B, okBox, w6);
        Check(w6.DboxAck == ((0x05 << 8) | 2), $"0x04B success raises the ack (got {w6.DboxAck})");

        var badBox = new byte[20];
        ServerPacketHeader(badBox, 0x04B);
        badBox[4] = 0x05; badBox[6] = 3; badBox[12] = 0x4B;       // same command, different slot, refused
        XiHeadless.Game.PacketParsers.Dispatch(0x04B, badBox, w6);
        Check(w6.DboxAck == ((0x05 << 8) | 2), $"0x04B refusal does NOT raise the ack (got {w6.DboxAck})");
        Check(w6.DboxResult == (((0x05 << 8) | 3) << 8 | 0x4B), $"0x04B refusal is recorded (got 0x{w6.DboxResult:X})");

        GD.Print(fails == 0 ? "[pcfields] PASS all checks" : $"[pcfields] FAIL {fails} check(s)");
        GD.Print("[pcfields] DONE");
    }

    /// Zone dialog bank discovery (VELLICHOR_DMSGMAP=<tsv>). The TSV is zoneId, entry index, expected text,
    /// built from the server's own per-zone IDs.lua tables, so a hit means the decoded entry at that index
    /// is the exact line the server sends for that zone. Scans a file id range and prints zone -> file id
    /// for every file that matches, which is how the mapping was worked out rather than guessed.
    private void DMsgZoneMap(string tsv)
    {
        var want = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Index, string Text)>>();
        foreach (string line in System.IO.File.ReadAllLines(tsv))
        {
            var f = line.Split('\t');
            if (f.Length < 3 || !int.TryParse(f[0], out int z) || !int.TryParse(f[1], out int i)) continue;
            if (!want.TryGetValue(z, out var l)) want[z] = l = new System.Collections.Generic.List<(int, string)>();
            l.Add((i, f[2]));
        }
        if (int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_DMSGMAP_BASE"), out int basis))
        {
            // Hypothesis test: dialog file id = basis + zoneId. Scores every fingerprinted zone against the
            // one file the rule predicts, so a high pass rate is evidence for the rule and not for a search.
            int zones = 0, perfect = 0, partial = 0, zero = 0, missing = 0;
            foreach (var (z, list) in want)
            {
                byte[]? r;
                try { r = _dat!.ReadFileId(basis + z); } catch { r = null; }
                var tt = r is null ? null : Vellichor.Dat.DMsgDecoder.Decode(r);
                if (tt is null) { missing++; GD.Print($"[dmsgmap] zone {z} -> file {basis + z} NOT a d_msg"); continue; }
                zones++;
                int score = 0;
                foreach (var (idx, text) in list)
                    if (idx < tt.Count && tt.Text(idx).Contains(text, System.StringComparison.Ordinal)) score++;
                if (score == list.Count) perfect++;
                else if (score > 0) partial++;
                else { zero++; GD.Print($"[dmsgmap] zone {z} ({Vellichor.Render.ZoneCatalog.NameFor(z) ?? "?"}) -> file {basis + z}: 0/{list.Count}"); }
            }
            GD.Print($"[dmsgmap] base {basis}: {zones} zones tested, {perfect} all lines matched, {partial} some, {zero} none, {missing} no file");
            GD.Print("[dmsgmap] DONE");
            return;
        }
        int lo = int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_DMSGMAP_LO"), out int a) ? a : 6300;
        int hi = int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_DMSGMAP_HI"), out int b) ? b : 6800;
        GD.Print($"[dmsgmap] {want.Count} zones fingerprinted, scanning file ids {lo}-{hi}");
        int files = 0, hits = 0;
        for (int id = lo; id <= hi; id++)
        {
            byte[]? raw;
            try { raw = _dat!.ReadFileId(id); } catch { continue; }
            if (raw is null || raw.Length < 32) continue;
            var t = Vellichor.Dat.DMsgDecoder.Decode(raw);
            if (t is null) continue;
            files++;
            int bestZone = -1, bestScore = 0;
            foreach (var (z, list) in want)
            {
                int score = 0;
                foreach (var (idx, text) in list)
                {
                    if (idx >= t.Count) continue;
                    if (t.Text(idx).Contains(text, System.StringComparison.Ordinal)) score++;
                }
                if (score > bestScore) { bestScore = score; bestZone = z; }
            }
            if (bestScore > 0)
            {
                hits++;
                GD.Print($"[dmsgmap] file {id} entries {t.Count} -> zone {bestZone} ({Vellichor.Render.ZoneCatalog.NameFor(bestZone) ?? "?"}) score {bestScore}/{want[bestZone].Count} delta {id - bestZone}");
            }
        }
        GD.Print($"[dmsgmap] {files} d_msg files in range, {hits} matched a zone");
        GD.Print("[dmsgmap] DONE");
    }

    /// GearSwap compatibility probe (VELLICHOR_GSPROBE=<path to the GearSwap folder>). Points package.path
    /// at Windower's own Lua libs, installs the globals GearSwap expects before its first line runs, then
    /// loads the real gearswap.lua and reports how far it gets. The point is a precise gap list, not a pass:
    /// each run names the next thing the addon asks for that we do not provide.
    private static void GearSwapProbe(string gsPath)
    {
        string libs = System.IO.Path.GetFullPath(System.IO.Path.Combine(gsPath, "..", "libs"));
        // Our own shims come first on the path: `pack` is a native module in Windower and has no Lua file
        // there, so it has to come from us.
        string ownLibs = ProjectSettings.GlobalizePath("res://addons/libs");
        GD.Print($"[gsprobe] GearSwap at {gsPath}");
        GD.Print($"[gsprobe] Windower libs at {libs} (exists: {System.IO.Directory.Exists(libs)})");
        try
        {
            XiHeadless.Net.PacketHooks.Clear();
            using var host = new Vellichor.Addon.AddonHost();
            // Everything GearSwap touches before and during its requires. Kept in Lua so the probe reflects
            // what an addon actually sees rather than what the C# surface happens to expose.
            string prelude = $@"
                package.path = [[{ownLibs.Replace("\\", "/")}/?.lua;{libs.Replace("\\", "/")}/?.lua;{gsPath.Replace("\\", "/")}/?.lua;]] .. package.path
                _addon = {{ name = 'GearSwap', version = '0', author = '', commands = {{}},
                            path = [[{gsPath.Replace("\\", "/")}/]] }}
                windower = windower or {{}}
                windower.addon_path = _addon.path
                windower.windower_path = [[{gsPath.Replace("\\", "/")}/../../]]
                windower.file_exists = function(p) local f = io.open(p, 'r'); if f then f:close(); return true end return false end
                windower.dir_exists = function() return false end
                windower.create_dir = function() return true end
                windower.get_dir = function() return {{}} end
                windower.debug = function() end
                windower.text = windower.text or {{ create = function() end, delete = function() end }}
                windower.prim = windower.prim or {{ create = function() end, delete = function() end }}
                windower.register_event = windower.register_event or function() return 0 end
                windower.send_command = function() end
                windower.get_windower_settings = windower.get_windower_settings or function() return {{ ui_x_res = 1920, ui_y_res = 1080 }} end
                _raw = {{ error = error, print = print, require = require }}
            ";
            var perr = host.Load(prelude);
            if (perr is not null) { GD.Print($"[gsprobe] FAIL prelude: {perr}"); return; }

            var err = host.Load($"return dofile([[{gsPath.Replace("\\", "/")}/gearswap.lua]])");
            if (err is null)
            {
                GD.Print("[gsprobe] PASS gearswap.lua loaded with no error");
                // Loading without error is not the same as being initialised. Check the structures GearSwap
                // builds during startup and the command handler it registers, which is what a player uses.
                foreach (var (expr, what) in new (string, string)[]
                         {
                             ("tostring(_addon and _addon.version)", "_addon.version"),
                             ("tostring(type(gearswap_disabled))", "gearswap_disabled flag"),
                             ("tostring(type(windower.register_event))", "register_event present"),
                             ("tostring(type(res.bags.equippable))", "res query API live"),
                             ("tostring(type(sets))", "sets table"),
                             ("tostring(type(player))", "player table"),
                             ("tostring(#(_raw and 'ok' or ''))", "_raw preserved"),
                         })
                {
                    var v = host.EvalString($"return {expr}");
                    GD.Print($"[gsprobe]   {what} = {v}");
                }
                // Which events it actually registered. A dropped event makes an addon look loaded while
                // never reacting, which is worse than an error, so enumerate rather than assume.
                var evs = host.EvalString(@"
                    local names = {}
                    for k, v in pairs(windower._events or {}) do names[#names+1] = k .. '(' .. #v .. ')' end
                    table.sort(names)
                    return table.concat(names, ', ')");
                GD.Print($"[gsprobe] registered events: {evs}");

                // Drive a real command through, the way a player typing //gs would.
                var cmdOut = host.EvalString(@"
                    if not (windower._events and windower._events['addon command']) then return 'no handler' end
                    local ok, err = pcall(windower.raise_event, 'addon command', 'validate')
                    return ok and 'handled' or ('error: ' .. tostring(err))");
                GD.Print($"[gsprobe] //gs validate -> {cmdOut}");

                // And a login event, which is what makes GearSwap load a job file.
                var loginOut = host.EvalString(@"
                    if not (windower._events and windower._events['login']) then return 'no handler' end
                    local ok, err = pcall(windower.raise_event, 'login', 'Zenku')
                    return ok and 'handled' or ('error: ' .. tostring(err))");
                GD.Print($"[gsprobe] login event -> {loginOut}");
            }
            else GD.Print($"[gsprobe] stopped at: {err}");
            XiHeadless.Net.PacketHooks.Clear();
        }
        catch (System.Exception e) { GD.Print($"[gsprobe] FAIL exception: {e.GetType().Name}: {e.Message}"); }
        GD.Print("[gsprobe] DONE");
    }

    /// Addon event plumbing check (VELLICHOR_EVENTTEST=1). Loads the real addons folder through the real
    /// loader, raises each lifecycle event, and reads the counters back out of the addon's own Lua state.
    /// Verifies the path a shipped addon actually takes, not a harness shortcut.
    private static void AddonEventSelfTest()
    {
        try
        {
            XiHeadless.Net.PacketHooks.Clear();
            using var loader = new Vellichor.Addon.AddonLoader();
            int n = loader.LoadAll();
            GD.Print($"[eventtest] loaded {n} addon(s)");

            loader.RaiseEvent("addon command", "ep", "status");
            loader.RaiseEvent("login", "Zenku");
            loader.RaiseEvent("zone change", "241");
            loader.RaiseEvent("status change", "1", "0");

            string? probe = null;
            foreach (var h in loader.Hosts)
            {
                var v = h.EvalString("return _ep and (_ep.command..','.._ep.login..','.._ep.zone..','.._ep.status..','.._ep.last) or nil");
                if (v is not null && !v.StartsWith("ERR:")) { probe = v; break; }
            }
            if (probe is null) { GD.Print("[eventtest] FAIL eventprobe addon not found or did not run"); return; }
            GD.Print($"[eventtest] counters (command,login,zone,status,last) = {probe}");
            GD.Print(probe.StartsWith("1,1,1,1,")
                ? "[eventtest] PASS every lifecycle event reached the addon exactly once"
                : "[eventtest] FAIL not every event arrived");
            GD.Print(probe.EndsWith("0->1")
                ? "[eventtest] PASS status change carried both old and new"
                : "[eventtest] FAIL status change arguments wrong");
            XiHeadless.Net.PacketHooks.Clear();
        }
        catch (System.Exception e) { GD.Print($"[eventtest] FAIL exception: {e.GetType().Name}: {e.Message}"); }
        GD.Print("[eventtest] DONE");
    }

    /// Ashita addon probe (VELLICHOR_ASHPROBE=<path to an addon folder>). Same shape as the GearSwap probe:
    /// point package.path at Ashita's own libs, install the globals an Ashita addon expects before its first
    /// line, then load it and report exactly where it stops.
    private static void AshitaProbe(string addonPath)
    {
        string name = System.IO.Path.GetFileName(addonPath.TrimEnd('/'));
        string libs = System.IO.Path.GetFullPath(System.IO.Path.Combine(addonPath, "..", "libs"));
        string own = ProjectSettings.GlobalizePath("res://addons/libs");
        GD.Print($"[ashprobe] addon '{name}' at {addonPath}");
        GD.Print($"[ashprobe] Ashita libs at {libs} (exists: {System.IO.Directory.Exists(libs)})");
        try
        {
            XiHeadless.Net.PacketHooks.Clear();
            using var host = new Vellichor.Addon.AddonHost();
            string prelude = $@"
                package.path = [[{own.Replace("\\", "/")}/?.lua;{libs.Replace("\\", "/")}/?.lua;{addonPath.Replace("\\", "/")}/?.lua;]] .. package.path
                addon = {{ name = '{name}', author = '', version = '0', desc = '', link = '' }}
                AshitaCore = AshitaCore or {{}}
                -- Ashita's constant enums (FrameAnchor, LogLevel, FontDrawFlags, ...) are core globals its
                -- libraries index directly. Its own annotations file defines them as plain tables with no
                -- requires and no side effects, so running that is exact where transcribing would risk a
                -- wrong value.
                pcall(dofile, [[{libs.Replace("\\", "/")}/annotations/constants.lua]])
            ";
            var perr = host.Load(prelude);
            if (perr is not null) { GD.Print($"[ashprobe] FAIL prelude: {perr}"); return; }
            var err = host.Load($"return dofile([[{addonPath.Replace("\\", "/")}/{name}.lua]])");
            if (err is null)
            {
                GD.Print($"[ashprobe] PASS {name}.lua loaded with no error");
                var v = host.EvalString("return tostring(addon.name) .. ' v' .. tostring(addon.version)");
                GD.Print($"[ashprobe] addon identity = {v}");
                var ev = host.EvalString(@"
                    local names = {}
                    for k, v in pairs(_ashita_events or {}) do names[#names+1] = k .. '(' .. #v .. ')' end
                    table.sort(names)
                    return #names > 0 and table.concat(names, ', ') or '(none recorded)'");
                GD.Print($"[ashprobe] registered events: {ev}");
            }
            else GD.Print($"[ashprobe] stopped at: {err}");
            XiHeadless.Net.PacketHooks.Clear();
        }
        catch (System.Exception e) { GD.Print($"[ashprobe] FAIL exception: {e.GetType().Name}: {e.Message}"); }
        GD.Print("[ashprobe] DONE");
    }

    /// parse_action check (VELLICHOR_ACTTEST=1). Builds a 0x028 action packet bit by bit to the layout the
    /// game parser reads, hands it to windower.packets.parse_action, and asserts every field an addon
    /// consumes. Building the input with an independent writer is the point: if the reader drifts, the
    /// round trip fails rather than agreeing with itself.
    private static void ActionParseSelfTest()
    {
        try
        {
            XiHeadless.Net.PacketHooks.Clear();
            using var host = new Vellichor.Addon.AddonHost();

            // Independent bit writer, most significant bit first, matching the reader's convention.
            var bytes = new System.Collections.Generic.List<byte>();
            int acc = 0, nbits = 0;
            void Put(long v, int n)
            {
                for (int i = n - 1; i >= 0; i--)
                {
                    acc = (acc << 1) | (int)((v >> i) & 1);
                    if (++nbits == 8) { bytes.Add((byte)acc); acc = 0; nbits = 0; }
                }
            }
            for (int i = 0; i < 4; i++) bytes.Add(0);        // sub-packet header the reader skips
            Put(0x0102ABCD, 32);                              // actor
            Put(2, 6);                                        // target_count
            Put(0, 4);
            Put(4, 4);                                        // category: magic
            Put(144, 32);                                     // param: Fire
            Put(1234, 32);                                    // recast
            // target 1: one action
            Put(0x00005150, 32); Put(1, 4);
            Put(0, 3); Put(1, 2); Put(0, 12); Put(0, 5); Put(0, 5);
            Put(250, 17);                                     // damage
            Put(2, 10);                                       // message
            Put(0, 31); Put(0, 1); Put(0, 1);
            // target 2: one action
            Put(0x00005151, 32); Put(1, 4);
            Put(0, 3); Put(1, 2); Put(0, 12); Put(0, 5); Put(0, 5);
            Put(75, 17);
            Put(7, 10);
            Put(0, 31); Put(0, 1); Put(0, 1);
            while (nbits != 0) Put(0, 1);
            var pkt = bytes.ToArray();

            host.Load("_pkt = nil");
            var setErr = host.Load($"_pkt = string.char({string.Join(",", pkt)})");
            if (setErr is not null) { GD.Print($"[acttest] FAIL building packet: {setErr}"); return; }

            int fails = 0;
            void Check(string expr, string want, string what)
            {
                var got = host.EvalString($"local a = windower.packets.parse_action(_pkt) return tostring({expr})");
                if (got != want) { fails++; GD.Print($"[acttest] FAIL {what}: got {got} want {want}"); }
                else GD.Print($"[acttest] PASS {what} = {got}");
            }
            Check("a.actor_id", "16952269", "actor_id");   // 0x0102ABCD
            Check("a.target_count", "2", "target_count");
            Check("a.category", "4", "category");
            Check("a.param", "144", "param (spell id)");
            Check("a.recast", "1234", "recast");
            Check("a.targets[1].id", "20816", "target 1 id");
            Check("a.targets[1].action_count", "1", "target 1 action count");
            Check("a.targets[1].actions[1].param", "250", "target 1 damage");
            Check("a.targets[1].actions[1].message", "2", "target 1 message");
            Check("a.targets[2].id", "20817", "target 2 id");
            Check("a.targets[2].actions[1].param", "75", "target 2 damage");
            Check("a.targets[2].actions[1].message", "7", "target 2 message");
            GD.Print(fails == 0 ? "[acttest] PASS all 12 fields" : $"[acttest] FAIL {fails} field(s)");
            XiHeadless.Net.PacketHooks.Clear();
        }
        catch (System.Exception e) { GD.Print($"[acttest] FAIL exception: {e.GetType().Name}: {e.Message}"); }
        GD.Print("[acttest] DONE");
    }

    /// Degenerate-normal check (VELLICHOR_NORMTEST=<dat path>[,<dat path>...]). Decodes real DATs and reports
    /// how many vertex normals came back degenerate and whether any non-finite normal survived into the mesh.
    /// The DAT review found 26 such meshes across 5740 files; the fix is in the decoder so every consumer
    /// benefits, and this proves it against the two pinned culprits.
    private void NormalSelfTest(string paths)
    {
        int fails = 0;
        // First prove the guard itself handles the inputs that make Vector3.Normalize return NaN. Without
        // this, a sweep finding zero degenerate normals is ambiguous: it could mean the guard works or that
        // it is never reached.
        var guard = Vellichor.Dat.ModelDecoder.NormalGuardSelfTest();
        if (guard is null) GD.Print("[normtest] PASS guard handles zero, tiny, NaN and infinite normals");
        else { GD.Print($"[normtest] FAIL guard: {guard}"); fails++; }
        foreach (var raw in paths.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
        {
            string path = raw.Trim();
            if (!System.IO.File.Exists(path)) { GD.Print($"[normtest] FAIL missing {path}"); fails++; continue; }
            Vellichor.Dat.ModelDecoder.DegenerateNormals = 0;
            int bad = 0, verts = 0, meshes = 0;
            try
            {
                var bytes = System.IO.File.ReadAllBytes(path);
                // Two decode paths, because the reported warning only fires on one of them. The viewer's
                // normal open uses DecodeCharacterMeshes; the SLOTSCAN metric binds the same DAT to a race
                // skeleton as if it were an equipment part, and that is where a two-bone blend can produce
                // cancelling normals. Both are checked so the fix is proven where the bug actually was.
                var model = new System.Collections.Generic.List<Vellichor.Dat.MeshData>();
                model.AddRange(Vellichor.Dat.ModelDecoder.DecodeCharacterMeshes(bytes));
                int selfContained = model.Count;
                foreach (var rel in new[] { "ROM/27/82.dat", "ROM/32/58.dat", "ROM/51/89.dat" })
                {
                    string abs = System.IO.Path.Combine(_corpusDir, rel.Replace('/', System.IO.Path.DirectorySeparatorChar)[..^4] + ".DAT");
                    if (!System.IO.File.Exists(abs)) continue;
                    try
                    {
                        var skelDat = System.IO.File.ReadAllBytes(abs);
                        Vellichor.Dat.ModelDecoder.Skeleton? sk = null;
                        foreach (var c in Vellichor.Dat.ChunkReader.Walk(skelDat))
                            if (c.Type == 0x29) { sk = Vellichor.Dat.ModelDecoder.DecodeSkeleton(skelDat[c.PayloadOffset..(c.PayloadOffset + c.PayloadLength)]); break; }
                        if (sk is null) continue;
                        // SLOTSCAN's metric forces every vertex onto one bone, which is the case the
                        // report's warnings came from, so sweep a few forced bones as well as the natural bind.
                        foreach (int forceBone in new[] { -1, 0, 1, 2 })
                            model.AddRange(Vellichor.Dat.ModelDecoder.DecodeMeshesWithSkeleton(bytes, sk, forceBone, null));
                    }
                    catch { }
                }
                GD.Print($"[normtest]   ({selfContained} self-contained + {model.Count - selfContained} skeleton-bound meshes)");
                foreach (var md in model)
                {
                    meshes++;
                    if (md.Normals is not { Length: > 0 }) continue;
                    for (int i = 0; i + 2 < md.Normals.Length; i += 3)
                    {
                        verts++;
                        float x = md.Normals[i], y = md.Normals[i + 1], z = md.Normals[i + 2];
                        if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) ||
                            float.IsInfinity(x) || float.IsInfinity(y) || float.IsInfinity(z)) bad++;
                    }
                }
            }
            catch (System.Exception e) { GD.Print($"[normtest] FAIL {System.IO.Path.GetFileName(path)}: {e.GetType().Name}: {e.Message}"); fails++; continue; }
            int replaced = Vellichor.Dat.ModelDecoder.DegenerateNormals;
            GD.Print($"[normtest] {System.IO.Path.GetFileName(path)}: {meshes} mesh(es), {verts} normals, " +
                     $"{replaced} degenerate replaced, {bad} non-finite remaining");
            if (bad != 0) { GD.Print("[normtest] FAIL a non-finite normal survived into the mesh"); fails++; }
        }
        GD.Print(fails == 0 ? "[normtest] PASS no non-finite normals reach the mesh" : $"[normtest] FAIL {fails}");
        GD.Print("[normtest] DONE");
    }

    /// Hotbar check (VELLICHOR_HOTBARTEST=1). Confirms the bar is driven by the macro store rather than a
    /// parallel list: writes a macro, refreshes, and asserts the slot label follows; then cycles the palette
    /// and asserts the labels change to the other palette's macros; then fires a slot and asserts it runs
    /// through the same RunMacro the number keys use.
    private bool _hotbarTest;

    private void HotbarSelfTest()
    {
        // The HUD is built well after _Ready, so wait for it rather than failing on a timing accident.
        if (_hud is null) return;
        _hotbarTest = false;
        // In-memory only: a probe macro must never land in the player's real palette.
        Vellichor.Controls.Macros.Transient = true;
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[hotbartest] PASS {what}" : $"[hotbartest] FAIL {what}");
        }

        // Write into the shared store, not into the bar.
        Vellichor.Controls.Macros.Set(0, 4, "ProbeA", new[] { "/echo hotbar-a" });
        Vellichor.Controls.Macros.Set(1, 4, "ProbeB", new[] { "/echo hotbar-b" });
        _hud.RefreshHotbar();
        Check(_hud.HotbarLabel(4).Contains("ProbeA"), $"slot 5 shows the Ctrl macro ({_hud.HotbarLabel(4)})");

        _hud.CycleHotbarPalette();
        Check(_hud.HotbarLabel(4).Contains("ProbeB"), $"after cycling, slot 5 shows the Alt macro ({_hud.HotbarLabel(4)})");
        _hud.CycleHotbarPalette();
        Check(_hud.HotbarLabel(4).Contains("ProbeA"), "cycling wraps back to Ctrl");

        // Empty slots must be disabled, not silently clickable.
        Vellichor.Controls.Macros.Set(0, 8, "", System.Array.Empty<string>());
        _hud.RefreshHotbar();
        Check(_hud.HotbarDisabled(8), "an empty slot is disabled");

        // Firing goes through the same RunMacro the keys use: watch for the echo landing in the chat log.
        var ws = ActiveState;
        int before = ws?.ChatLog.Count ?? 0;
        _hud.FireHotbarSlot(4);
        int after = ws?.ChatLog.Count ?? 0;
        Check(after > before, $"clicking slot 5 ran the macro (chat lines {before} -> {after})");

        // Put the store back the way it was, so a later run in the same session is not reading probe data.
        Vellichor.Controls.Macros.Load();
        Vellichor.Controls.Macros.Transient = false;
        _hud.RefreshHotbar();
        GD.Print(fails == 0 ? "[hotbartest] PASS all checks" : $"[hotbartest] FAIL {fails} check(s)");
        GD.Print("[hotbartest] DONE");
    }

    private static void LinkSelfTest()
    {
        int fails = 0;
        void Check(bool ok, string what)
        {
            if (!ok) fails++;
            GD.Print(ok ? $"[linktest] PASS {what}" : $"[linktest] FAIL {what}");
        }
        var B = Vellichor.Net.EntityBridge.IsDropped;
        Check(!B(1000, 5000, 10), "4s of silence is not a drop at a 10s timeout");
        Check(!B(1000, 11000, 10), "exactly 10s is not yet a drop");
        Check(B(1000, 11001, 10), "10.001s of silence is a drop");
        Check(!B(0, 999999, 10), "never having received anything is a failed zone-in, not a drop");
        Check(!B(1000, 999999, 0), "a 0 timeout disables the watchdog");
        Check(B(1000, 999999, 1), "a 1s timeout still trips");

        var br = new Vellichor.Net.EntityBridge();
        Check(!br.CanReconnect, "a fresh bridge has no session to reconnect with");
        br.RememberSession("host", "ver", "acct", "pw", new XiHeadless.Net.XiClient.CharSlot(1, "Zenku"));
        Check(br.CanReconnect, "after RememberSession a reconnect is possible");
        Check(!br.LinkDropped, "not in world means not dropped");
        Check(br.ReconnectAttempts == 0, "attempt counter starts at zero");

        GD.Print(fails == 0 ? "[linktest] PASS all 10 checks" : $"[linktest] FAIL {fails} check(s)");
        GD.Print("[linktest] DONE");
    }

    private static void LuaRaceSelfTest()
    {
        const int packets = 4000, ticks = 2000;
        try
        {
            XiHeadless.Net.PacketHooks.Clear();
            using var host = new Vellichor.Addon.AddonHost();
            var err = host.Load(@"
                _n_pkt = 0
                _n_tick = 0
                register_incoming(function(id, data) _n_pkt = _n_pkt + 1 return data end)
                __vellichor_register_prerender(function() _n_tick = _n_tick + 1 end)
            ");
            if (err is not null) { GD.Print($"[luarace] FAIL load: {err}"); return; }

            int hookRuns = 0, blocked = 0;
            var net = System.Threading.Tasks.Task.Run(() =>
            {
                var buf = new byte[] { 0x28, 0x00, 0x00, 0x00, 0x01, 0x02, 0x03, 0x04 };
                for (int i = 0; i < packets; i++)
                {
                    var r = XiHeadless.Net.PacketHooks.RunIncoming(0x28, buf);
                    if (r is null) System.Threading.Interlocked.Increment(ref blocked);
                    else System.Threading.Interlocked.Increment(ref hookRuns);
                }
            });

            int evals = 0;
            for (int i = 0; i < ticks; i++)
            {
                host.Tick();
                if (i % 100 == 0 && host.EvalString("return tostring(_n_pkt)") is { } v && !v.StartsWith("ERR:")) evals++;
            }
            net.Wait(30000);

            string pkt = host.EvalString("return tostring(_n_pkt)") ?? "nil";
            string tick = host.EvalString("return tostring(_n_tick)") ?? "nil";
            GD.Print($"[luarace] hookRuns={hookRuns} blocked={blocked} evals={evals} " +
                     $"lua _n_pkt={pkt} _n_tick={tick} maxGateWait={host.MaxGateWaitMs:0.00}ms");
            bool ok = hookRuns == packets && blocked == 0
                      && pkt == packets.ToString() && tick == ticks.ToString();
            GD.Print(ok
                ? $"[luarace] PASS {packets} hook calls and {ticks} ticks interleaved with no loss"
                : $"[luarace] FAIL counters do not match (expected {packets}/{ticks})");
            // The state must still work after the race, not just have survived it.
            string after = host.EvalString("return tostring(1 + 1)") ?? "nil";
            GD.Print(after == "2" ? "[luarace] PASS state still usable" : $"[luarace] FAIL state unusable: {after}");
            XiHeadless.Net.PacketHooks.Clear();
        }
        catch (System.Exception e) { GD.Print($"[luarace] FAIL exception: {e.GetType().Name}: {e.Message}"); }
        GD.Print("[luarace] DONE");
    }

    private static void LoaderSelfTest()
    {
        try
        {
            XiHeadless.Net.PacketHooks.Clear();
            using var loader = new Vellichor.Addon.AddonLoader();
            int n = loader.LoadAll();
            GD.Print($"[loadertest] loaded {n} addon(s)");
            // Observe-only hook: the packet passes through unchanged, and the addon counts it.
            var r = XiHeadless.Net.PacketHooks.RunIncoming(0x28, new byte[] { 0x01, 0x02, 0x03 });
            GD.Print(r is { Length: 3 } rr && rr[0] == 0x01
                ? "[loadertest] PASS ping observed incoming (passthrough intact)"
                : "[loadertest] FAIL ping passthrough");
            loader.Tick(); loader.Tick();
            var t = loader.Hosts.Count > 0 ? loader.Hosts[0].EvalString("return _ping_ticks..'/'.._ping_pkts") : "no-host";
            GD.Print(t == "2/1" ? "[loadertest] PASS ping prerender=2 pkts=1" : $"[loadertest] FAIL ping counters: {t}");
            XiHeadless.Net.PacketHooks.Clear();
        }
        catch (System.Exception e) { GD.Print($"[loadertest] FAIL exception: {e.Message}"); }
        GD.Print("[loadertest] DONE");
    }

    /// Offline verification that a Lua addon can hook packets end-to-end: load an addon that registers an
    /// incoming hook (rewrite byte 0, block a specific id), then push synthetic packets through PacketHooks
    /// and confirm the Lua code ran. Run with VELLICHOR_ADDONTEST=1.
    private static void AddonSelfTest()
    {
        try
        {
            XiHeadless.Net.PacketHooks.Clear();
            var host = new Vellichor.Addon.AddonHost();
            var err = host.Load(@"
                register_incoming(function(id, data)
                    if id == 0x99 then return false end
                    return string.char(0xAA) .. data:sub(2)
                end)");
            if (err != null) { GD.Print($"[addontest] FAIL load: {err}"); GD.Print("[addontest] DONE"); return; }

            var rewritten = XiHeadless.Net.PacketHooks.RunIncoming(0x28, new byte[] { 0x01, 0x02, 0x03, 0x04 });
            GD.Print(rewritten is { Length: 4 } r && r[0] == 0xAA && r[1] == 0x02
                ? "[addontest] PASS lua rewrote incoming byte0 -> 0xAA"
                : $"[addontest] FAIL rewrite: {(rewritten == null ? "null" : System.BitConverter.ToString(rewritten))}");

            var blocked = XiHeadless.Net.PacketHooks.RunIncoming(0x99, new byte[] { 0x01, 0x02 });
            GD.Print(blocked is null ? "[addontest] PASS lua blocked id 0x99" : "[addontest] FAIL block");

            // Real Windower API shape: an addon that uses windower.register_event('incoming chunk', ...).
            XiHeadless.Net.PacketHooks.Clear();
            using var host2 = new Vellichor.Addon.AddonHost();
            var e2 = host2.Load(@"
                windower.register_event('incoming chunk', function(id, data)
                    if id == 0x0A then return string.char(0xBB) .. data:sub(2) end
                end)");
            if (e2 != null) GD.Print($"[addontest] FAIL windower load: {e2}");
            else
            {
                var w = XiHeadless.Net.PacketHooks.RunIncoming(0x0A, new byte[] { 0x01, 0x02, 0x03 });
                GD.Print(w is { } ww && ww[0] == 0xBB
                    ? "[addontest] PASS windower.register_event('incoming chunk') rewrote byte0 -> 0xBB"
                    : "[addontest] FAIL windower chunk");
            }
            XiHeadless.Net.PacketHooks.Clear();

            // windower.ffxi.get_player() reads live WorldState into a Lua table.
            var ws = new XiHeadless.Game.WorldState { MyName = "Zenku", MyId = 0x1234, MainJob = 21, MainJobLevel = 73 };
            using var host3 = new Vellichor.Addon.AddonHost(() => ws);
            var s = host3.EvalString("local p = windower.ffxi.get_player(); return p.name..' '..p.main_job_id..'/'..p.main_job_level");
            GD.Print(s == "Zenku 21/73"
                ? "[addontest] PASS windower.ffxi.get_player() -> Zenku 21/73"
                : $"[addontest] FAIL get_player: {s}");

            // windower.ffxi.get_mob_by_target('t') reads the current target entity.
            ws.Entities[0x777] = new XiHeadless.Game.Entity { Id = 0x777, Index = 55, Name = "Orcish Fodder", Hpp = 82 };
            ws.CurrentTargetId = 0x777;
            var t = host3.EvalString("local m = windower.ffxi.get_mob_by_target('t'); return m and (m.name..' '..m.hpp) or 'nil'");
            GD.Print(t == "Orcish Fodder 82"
                ? "[addontest] PASS windower.ffxi.get_mob_by_target('t') -> Orcish Fodder 82"
                : $"[addontest] FAIL get_mob_by_target: {t}");

            // windower.ffxi.get_items() reads the inventory into Lua tables.
            ws.Inventory[((byte)0, (byte)1)] = 4096; ws.InventoryQty[((byte)0, (byte)1)] = 12;
            ws.Inventory[((byte)0, (byte)2)] = 640;  ws.InventoryQty[((byte)0, (byte)2)] = 1;
            var it = host3.EvalString("local inv = windower.ffxi.get_items().inventory; return #inv..' '..inv[1].id..'x'..inv[1].count");
            GD.Print(it == "2 4096x12"
                ? "[addontest] PASS windower.ffxi.get_items() -> 2 items, first 4096x12"
                : $"[addontest] FAIL get_items: {it}");

            // windower.add_to_chat: an addon prints into the client chat log.
            int before = 0; try { before = ws.ChatLog.Count; } catch { }
            host3.Load("windower.add_to_chat(0, 'addon says hi')");
            string last = ""; try { if (ws.ChatLog.Count > before) last = ws.ChatLog[^1].Message; } catch { }
            GD.Print(last == "addon says hi"
                ? "[addontest] PASS windower.add_to_chat -> chat log got 'addon says hi'"
                : $"[addontest] FAIL add_to_chat: '{last}'");

            // register_event('prerender') fires each host Tick.
            host3.Load("_ticks = 0; windower.register_event('prerender', function() _ticks = _ticks + 1 end)");
            host3.Tick(); host3.Tick(); host3.Tick();
            var tk = host3.EvalString("return tostring(_ticks)");
            GD.Print(tk == "3" ? "[addontest] PASS prerender fired 3x" : $"[addontest] FAIL prerender: {tk}");
            XiHeadless.Net.PacketHooks.Clear();

            // Ashita surface: an addon using ashita.events.register('packet_in', ...) hooks + blocks a packet.
            using var host4 = new Vellichor.Addon.AddonHost();
            var ae = host4.Load(@"
                ashita.events.register('packet_in', 'test', function(e)
                    if e.id == 0x0B then e.blocked = true end
                end)");
            if (ae != null) GD.Print($"[addontest] FAIL ashita load: {ae}");
            else
            {
                var ab = XiHeadless.Net.PacketHooks.RunIncoming(0x0B, new byte[] { 1, 2 });
                GD.Print(ab is null ? "[addontest] PASS ashita.events.register('packet_in') blocked id 0x0B"
                                    : "[addontest] FAIL ashita block");
            }
            XiHeadless.Net.PacketHooks.Clear();

            // windower.packets.inject_outgoing routes through AddonBridge to the connection sink.
            int gotId = -1; byte[] gotData = System.Array.Empty<byte>();
            Vellichor.Addon.AddonBridge.InjectOutgoing = (id, data) => { gotId = id; gotData = data; };
            host4.Load("windower.packets.inject_outgoing(0x50, string.char(1,2,3,4,5))");
            GD.Print(gotId == 0x50 && gotData.Length == 5 && gotData[4] == 5
                ? "[addontest] PASS windower.packets.inject_outgoing -> sink got id 0x50, 5 bytes"
                : $"[addontest] FAIL inject_outgoing: id={gotId} len={gotData.Length}");
            Vellichor.Addon.AddonBridge.InjectOutgoing = null;

            // windower.ffxi.set_equip routes to the equip sink (GearSwap's gear-swap call).
            int eqSlot = -1, eqInv = -1, eqBag = -1;
            Vellichor.Addon.AddonBridge.Equip = (es, iv, bg) => { eqSlot = es; eqInv = iv; eqBag = bg; };
            host4.Load("windower.ffxi.set_equip(5, 30, 0)"); // body <- inventory slot 30, main bag
            GD.Print(eqSlot == 5 && eqInv == 30 && eqBag == 0
                ? "[addontest] PASS windower.ffxi.set_equip -> equip sink (slot 5, inv 30, bag 0)"
                : $"[addontest] FAIL set_equip: {eqSlot}/{eqInv}/{eqBag}");
            Vellichor.Addon.AddonBridge.Equip = null;

            // Auto-translate resources + windower.chat.input.
            Vellichor.Net.AutoTranslate.Load(ProjectSettings.GlobalizePath("res://data"));
            var at = host4.EvalString("local r = require('resources'); return r.auto_translates[66050].en");
            GD.Print(at == "Greetings"
                ? "[addontest] PASS res.auto_translates[66050].en = Greetings"
                : $"[addontest] FAIL res.auto_translates: {at}");
            var atk = host4.EvalString("return tostring(windower.auto_translate_key('Greetings'))");
            GD.Print(atk == "66050"
                ? "[addontest] PASS windower.auto_translate_key('Greetings') = 66050"
                : $"[addontest] FAIL auto_translate_key: {atk}");
            string? chatLine = null;
            Vellichor.Addon.AddonBridge.ChatInput = t => chatLine = t;
            host4.Load("windower.chat.input('/p pulling {Greetings}')");
            GD.Print(chatLine == "/p pulling {Greetings}"
                ? "[addontest] PASS windower.chat.input -> chat sink"
                : $"[addontest] FAIL chat.input: {chatLine}");
            Vellichor.Addon.AddonBridge.ChatInput = null;

            // res library (GearSwap): res.items[id].name, via require('resources').
            var rs = host4.EvalString("local r = require('resources'); return r.items[4096].name");
            GD.Print(rs == "Fire Crystal"
                ? "[addontest] PASS res.items[4096].name -> Fire Crystal"
                : $"[addontest] FAIL resources: {rs}");
            // AshitaCore memory reads, in Ashita's method-call shape, off the live state (host3 has ws).
            var am = host3.EvalString("return AshitaCore:GetMemoryManager():GetPlayer():GetName()..'/'..AshitaCore:GetMemoryManager():GetPlayer():GetMainJob()");
            GD.Print(am == "Zenku/21"
                ? "[addontest] PASS AshitaCore:GetMemoryManager():GetPlayer() -> Zenku/21"
                : $"[addontest] FAIL ashita memory: {am}");
            // Settings surface exposed to BOTH frameworks (the API must exist even if our UI differs).
            var st1 = host3.EvalString("windower.settings_set('test.key','42'); return windower.settings_get('test.key')");
            var st2 = host3.EvalString("return tostring(AshitaCore:GetConfigurationManager():GetString('test','key'))");
            var st3 = host3.EvalString("local s = windower.get_windower_settings(); return s.x_res > 0 and 'res-ok' or 'res-bad'");
            var st4 = host3.EvalString("local k = windower.settings_keys(); return tostring(#k)");
            var st5 = host3.EvalString("return tostring(windower.settings_get('ui.font_size'))");
            GD.Print(int.TryParse(st4, out var nkeys) && nkeys >= 40 && st5 == "12"
                ? $"[addontest] PASS settings surface enumerable ({nkeys} keys, ui.font_size default 12)"
                : $"[addontest] FAIL settings surface: keys={st4} font={st5}");
            GD.Print(st1 == "42" && st2 == "42" && st3 == "res-ok"
                ? "[addontest] PASS settings API (windower get/set, AshitaCore config, window res)"
                : $"[addontest] FAIL settings: {st1}/{st2}/{st3}");
            var rs2 = host4.EvalString("local r = require('resources'); return r.abilities[343].name..'/'..r.buffs[40].name");
            GD.Print(rs2 == "Bolster/Protect"
                ? "[addontest] PASS res.abilities[343]=Bolster res.buffs[40]=Protect"
                : $"[addontest] FAIL res abilities/buffs: {rs2}");
            XiHeadless.Net.PacketHooks.Clear();
        }
        catch (System.Exception e) { GD.Print($"[addontest] FAIL exception: {e.Message}"); }
        GD.Print("[addontest] DONE");
    }

    /// Offline verification of the embedded LuaJIT runtime: run a chunk, read a return, confirm ffi + bit
    /// (the LuaJIT-only features GearSwap needs). Run with VELLICHOR_LUATEST=1.
    private static void LuaSelfTest()
    {
        try
        {
            using var lua = new Vellichor.Addon.LuaState();
            var err = lua.DoString("print('[lua] hello from luajit'); return 6+7");
            GD.Print(err != null ? $"[luatest] FAIL run: {err}" : $"[luatest] PASS return={lua.ToNum()}");
            var err2 = lua.DoString("local ok = pcall(require,'ffi'); return tostring(jit.version)..'  ffi='..tostring(ok)..'  bit='..tostring(bit.band(6,3))");
            GD.Print(err2 != null ? $"[luatest] FAIL feat: {err2}" : $"[luatest] PASS {lua.ToStr()}");
        }
        catch (System.Exception e) { GD.Print($"[luatest] FAIL exception: {e.Message}"); }
        GD.Print("[luatest] DONE");
    }

    /// Offline verification of the packet-hook layer: observe / modify / block / chain, both directions.
    /// Run with VELLICHOR_HOOKTEST=1. Logs one PASS/FAIL line per case (no server needed).
    private static void HookSelfTest()
    {
        int pass = 0, fail = 0;
        void Check(string name, bool ok) { if (ok) { pass++; GD.Print($"[hooktest] PASS {name}"); } else { fail++; GD.Print($"[hooktest] FAIL {name}"); } }

        // Observe: hook sees the id + bytes and passes them through unchanged.
        XiHeadless.Net.PacketHooks.Clear();
        int seenId = -1;
        XiHeadless.Net.PacketHooks.OnIncoming((id, data) => { seenId = id; return data; });
        var outp = XiHeadless.Net.PacketHooks.RunIncoming(0x28, new byte[] { 1, 2, 3, 4 });
        Check("incoming observe", seenId == 0x28 && outp is { Length: 4 } && outp[0] == 1);

        // Modify: hook rewrites a byte; the rewrite is what continues down the chain.
        XiHeadless.Net.PacketHooks.Clear();
        XiHeadless.Net.PacketHooks.OnIncoming((id, data) => { data[0] = 0xAA; return data; });
        outp = XiHeadless.Net.PacketHooks.RunIncoming(0x28, new byte[] { 1, 2, 3, 4 });
        Check("incoming modify", outp is { } m && m[0] == 0xAA);

        // Block: returning null drops the packet.
        XiHeadless.Net.PacketHooks.Clear();
        XiHeadless.Net.PacketHooks.OnIncoming((id, data) => null);
        Check("incoming block", XiHeadless.Net.PacketHooks.RunIncoming(0x28, new byte[] { 1 }) is null);

        // Chain: second hook sees the first hook's output.
        XiHeadless.Net.PacketHooks.Clear();
        XiHeadless.Net.PacketHooks.OnIncoming((id, data) => { data[0] += 1; return data; });
        byte chained = 0;
        XiHeadless.Net.PacketHooks.OnIncoming((id, data) => { chained = data[0]; return data; });
        XiHeadless.Net.PacketHooks.RunIncoming(0x28, new byte[] { 5 });
        Check("incoming chain", chained == 6);

        // Outgoing observe + block.
        XiHeadless.Net.PacketHooks.Clear();
        int outId = -1;
        XiHeadless.Net.PacketHooks.OnOutgoing((id, data) => { outId = id; return data; });
        var oo = XiHeadless.Net.PacketHooks.RunOutgoing(0x1A, new byte[] { 9, 9 });
        Check("outgoing observe", outId == 0x1A && oo is { Length: 2 });
        XiHeadless.Net.PacketHooks.Clear();
        XiHeadless.Net.PacketHooks.OnOutgoing((id, data) => null);
        Check("outgoing block", XiHeadless.Net.PacketHooks.RunOutgoing(0x1A, new byte[] { 9 }) is null);

        // A throwing hook must not break the chain (packet passes through).
        XiHeadless.Net.PacketHooks.Clear();
        XiHeadless.Net.PacketHooks.OnIncoming((id, data) => throw new System.Exception("boom"));
        Check("hook exception isolated", XiHeadless.Net.PacketHooks.RunIncoming(0x28, new byte[] { 7 }) is { } r && r[0] == 7);

        XiHeadless.Net.PacketHooks.Clear();
        GD.Print($"[hooktest] DONE pass={pass} fail={fail}");
    }

    /// Lock cosmetic appearance to gear set N's visible pieces (slots main..feet) via 0x053 Set.
    private void LockstyleSetCmd(int n)
    {
        var ws = ActiveState;
        if (ws is null || Vellichor.Controls.GearSets.Get(n) is not { } set) return;
        var items = new System.Collections.Generic.List<(byte, byte, byte, ushort)>();
        for (byte eslot = 0; eslot <= 8; eslot++) // main..feet are the visible slots
        {
            ushort id = set[eslot];
            if (id == 0) continue;
            byte c = 0, s = 0;
            try { foreach (var kv in ws.Inventory) if (kv.Value == id && kv.Key.slot != 0) { c = kv.Key.container; s = kv.Key.slot; break; } }
            catch { }
            items.Add((eslot, c, s, id));
        }
        _bridge?.SetLockstyle(3, items.ToArray());
        GD.Print($"[gear] lockstyle to set {n}: {items.Count} pieces");
    }

    /// Clear the cosmetic lockstyle (show real gear again).
    private void LockstyleOffCmd()
    {
        _bridge?.SetLockstyle(0, System.Array.Empty<(byte, byte, byte, ushort)>());
        GD.Print("[gear] lockstyle off");
    }

    /// Invite the current target (if a player) to the party (0x06E). Live only.
    private void InvitePartyTarget()
    {
        var ws = ActiveState;
        if (ws is null || ws.CurrentTargetId == 0 || !ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) return;
        _bridge?.InviteToParty(te.Id, te.Index);
        GD.Print($"[party] invite {te.Name}");
    }

    /// Leave the current party (0x06F). Live only.
    private void LeavePartyCmd() { _bridge?.LeaveParty(); GD.Print("[party] leave"); }

    /// Run macro slot (palette 0 = Ctrl, 1 = Alt) by executing each of its command lines in order.
    private void RunMacro(int palette, int slot)
    {
        var m = Vellichor.Controls.Macros.Get(palette, slot);
        if (m.Lines.Count == 0) return;
        GD.Print($"[macro] {Vellichor.Controls.Macros.PaletteName(palette)}-{(slot + 1) % 10} '{m.Name}'");
        foreach (var line in m.Lines) RunMacroLine(line);
    }

    /// Execute one macro command line by routing it to the existing verb layer. Supports the common retail
    /// commands; an unknown command is logged rather than silently dropped.
    private void RunMacroLine(string line)
    {
        line = line.Trim();
        if (line.Length == 0) return;
        if (!line.StartsWith('/')) { _bridge?.SendChat(0, line); return; }   // bare text = say
        int sp = line.IndexOf(' ');
        string cmd = (sp < 0 ? line[1..] : line[1..sp]).ToLowerInvariant();
        string arg = sp < 0 ? "" : line[(sp + 1)..].Trim().Trim('"');
        switch (cmd)
        {
            case "attack" or "at": ToggleEngage(); break;
            case "check" or "c": CheckTarget(); break;
            case "heal": _bridge?.SendRest(); break;
            case "sit": SitCmd(); break;
            case "follow": ToggleFollow(); break;
            case "ra" or "shoot": RangedAttack(); break;
            case "emote": if (byte.TryParse(arg, out var em)) DoEmoteCmd(em); break;
            case "equipset": if (int.TryParse(arg, out var es)) EquipGearSetCmd(es); break;
            case "lockstyle": if (int.TryParse(arg, out var ls)) LockstyleSetCmd(ls); break;
            case "ma" or "magic": { if (FindSpell(arg) is { } sid) CastSpell(sid); break; }
            case "ja" or "jobability": { if (FindAbility(arg) is { } aid) UseAbility(aid); break; }
            case "ws" or "weaponskill": { if (FindAbility(arg) is { } wid) UseWeaponskill(wid); break; }
            case "item" or "use": { if (FindItem(arg) is { } iid) UseItem(iid); break; }
            case "echo": if (ActiveState is { } es2) es2.AddChat(0, "", arg, es2.NowMs); break;
            case "say" or "s": _bridge?.SendChat(0, arg); break;
            case "p" or "party": _bridge?.SendChat(4, arg); break;
            case "sh" or "shout": _bridge?.SendChat(1, arg); break;
            case "l" or "linkshell": _bridge?.SendChat(5, arg); break;
            case "sea" or "search": SearchCmd(arg); break;
            // A leading // in FFXI is an addon command. Route it to every loaded addon's 'addon command'
            // handler, which is how //gs, //send and the rest reach the addon that owns them.
            case "/": AddonCommand(arg); break;
            case "who": SearchCmd(""); break;
            default: GD.Print($"[macro] unknown command '/{cmd}'"); break;
        }
    }

    // Player search state. The query itself blocks on a socket, so it runs on a worker and the results are
    // handed back through a lock; the menu and /sea both read the same last-result list.
    private const string SearchHost = "ffxi.network-gnomes.com";
    private readonly System.Collections.Generic.List<Vellichor.Net.SearchResult> _searchResults = new();
    private string _searchStatus = "idle";
    private bool _searchBusy;

    private readonly System.Collections.Generic.List<Vellichor.Net.AuctionListing> _ahItems = new();
    private readonly System.Collections.Generic.List<Vellichor.Net.AuctionSale> _ahSales = new();
    private string _ahStatus = "idle";
    private bool _ahBusy;

    /// Pull one auction category or one item's sale history off the search server. Same worker pattern as
    /// the player search: one request at a time, results handed back under a lock.
    private void RunAhQuery(string label, System.Func<Vellichor.Net.SearchClient, string> work)
    {
        if (_ahBusy) { GD.Print($"[ah] busy, dropped {label}"); return; }
        _ahBusy = true;
        _ahStatus = label + "...";
        System.Threading.Tasks.Task.Run(() =>
        {
            try { _ahStatus = work(new Vellichor.Net.SearchClient(SearchHost)); }
            catch (System.Exception e) { _ahStatus = $"failed: {e.GetType().Name}"; GD.Print($"[ah] {label} failed: {e.Message}"); }
            finally { _ahBusy = false; }
        });
    }

    /// /sea and /who. A bare "/who" or "/sea" lists everyone online; "/sea Name" filters by name; the
    /// filter menu covers job, level, race and nation.
    /// Dispatch an addon command. The first word names the addon's command (gs, send, ...) and the rest are
    /// its arguments, which is exactly the split Windower does before calling 'addon command'.
    private void AddonCommand(string line)
    {
        if (_addons is null) { GD.Print("[addon] no addons loaded (set VELLICHOR_ADDONS=1)"); return; }
        var parts = line.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        _addons.RaiseEvent("addon command", parts);
        GD.Print($"[addon] command '{string.Join(' ', parts)}' dispatched");
    }

    // Last values seen, so an event fires on a change rather than every frame.
    private string _lastAddonName = "";
    private int _lastAddonZone = -1;
    private byte _lastAddonStatus = 255;

    /// Raise the Windower lifecycle events addons expect. GearSwap loads a job file on login and re-reads
    /// gear on a zone change, so an addon that never sees these looks loaded and does nothing.
    private void AddonLifecycle(XiHeadless.Game.WorldState ws)
    {
        if (_addons is null) return;
        if (!string.IsNullOrEmpty(ws.MyName) && ws.MyName != _lastAddonName)
        {
            _lastAddonName = ws.MyName;
            _addons.RaiseEvent("login", ws.MyName);
            GD.Print($"[addon] login event for {ws.MyName}");
        }
        if (ws.ZoneId != _lastAddonZone)
        {
            if (_lastAddonZone >= 0) _addons.RaiseEvent("zone change", ws.ZoneId.ToString());
            _lastAddonZone = ws.ZoneId;
        }
        if (ws.ServerStatus != _lastAddonStatus)
        {
            if (_lastAddonStatus != 255) _addons.RaiseEvent("status change", ws.ServerStatus.ToString(), _lastAddonStatus.ToString());
            _lastAddonStatus = ws.ServerStatus;
        }
    }

    private void SearchCmd(string arg)
    {
        var q = new Vellichor.Net.SearchClient.Query();
        foreach (string tok in arg.Split(' ', System.StringSplitOptions.RemoveEmptyEntries))
        {
            if (byte.TryParse(tok, out var lvl) && lvl is >= 1 and <= 99)
            {
                if (q.MinLevel is null) q.MinLevel = lvl; else q.MaxLevel = lvl;
                continue;
            }
            byte job = 0;
            for (byte j = 1; j <= 22; j++)
                if (string.Equals(Vellichor.UI.Menus.GameData.Job(j), tok, System.StringComparison.OrdinalIgnoreCase))
                { job = j; break; }
            if (job != 0) { q.Job = job; continue; }
            q.Name ??= tok;
        }
        if (q.MinLevel is not null && q.MaxLevel is null) q.MaxLevel = q.MinLevel;
        StartSearch(q);
    }

    /// Kick off one search on a worker thread. Concurrent requests are dropped rather than queued: the
    /// search server allows only a handful of sockets per address.
    private void StartSearch(Vellichor.Net.SearchClient.Query q)
    {
        if (_searchBusy) { GD.Print("[search] already running"); return; }
        _searchBusy = true;
        _searchStatus = "searching...";
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var found = new Vellichor.Net.SearchClient(SearchHost).Search(q);
                lock (_searchResults)
                {
                    _searchResults.Clear();
                    _searchResults.AddRange(found);
                }
                _searchStatus = $"{found.Count} found";
                GD.Print($"[search] {found.Count} result(s)");
                var st = ActiveState;
                if (st is not null)
                {
                    st.AddChat(0, "", $"Search: {found.Count} player(s) found.", st.NowMs);
                    foreach (var r in found)
                        st.AddChat(0, "", $"  {r.Name} {Vellichor.UI.Menus.GameData.Job(r.MainJob)}{r.MainLvl} " +
                                          $"({Vellichor.Render.ZoneCatalog.NameFor(r.Zone) ?? $"zone {r.Zone}"})", st.NowMs);
                }
            }
            catch (System.Exception e) { _searchStatus = $"failed: {e.GetType().Name}"; GD.Print($"[search] failed: {e.Message}"); }
            finally { _searchBusy = false; }
        });
    }

    // Name -> id lookups for macro commands (case-insensitive, exact name match).
    private static ushort? FindSpell(string name)
    {
        foreach (var kv in Vellichor.UI.Menus.GameData.Spells)
            if (string.Equals(kv.Value, name, System.StringComparison.OrdinalIgnoreCase)) return kv.Key;
        return null;
    }
    private static ushort? FindAbility(string name)
    {
        foreach (var kv in XiHeadless.Game.Actions.Abilities)
            if (string.Equals(Vellichor.UI.Menus.GameData.AbilityName((ushort)kv.Value.Ability), name, System.StringComparison.OrdinalIgnoreCase))
                return (ushort)kv.Value.Ability;
        return null;
    }
    private static ushort? FindItem(string name)
    {
        foreach (var kv in Vellichor.UI.Menus.GameData.Items)
            if (string.Equals(kv.Value.Name, name, System.StringComparison.OrdinalIgnoreCase)) return kv.Key;
        return null;
    }

    /// Play an emote (0x05D), aimed at the current target if one is selected. Live only.
    private void DoEmoteCmd(byte emoteId)
    {
        var ws = ActiveState;
        uint tgt = 0; ushort tgtIdx = 0;
        if (ws is not null && ws.CurrentTargetId != 0 && ws.Entities.TryGetValue(ws.CurrentTargetId, out var te))
        { tgt = te.Id; tgtIdx = te.Index; }
        _bridge?.SendEmote(emoteId, tgt, tgtIdx);
        GD.Print($"[emote] #{emoteId}{(tgt != 0 ? $" -> {tgt}" : "")}");
    }

    /// The job emote, which needs the Param field the ordinary emote path leaves at zero.
    private void DoJobEmoteCmd(byte jobId)
    {
        var ws = ActiveState;
        uint tgt = 0; ushort tgtIdx = 0;
        if (ws is not null && ws.CurrentTargetId != 0 && ws.Entities.TryGetValue(ws.CurrentTargetId, out var te))
        { tgt = te.Id; tgtIdx = te.Index; }
        _bridge?.JobEmote(jobId, tgt, tgtIdx);
        GD.Print($"[emote] job emote {Vellichor.UI.Menus.GameData.Job(jobId)}");
    }

    /// Toggle sit / stand (0x0EA). Live only.
    private void SitCmd() { _bridge?.SendSit(0); GD.Print("[action] sit/stand toggle"); }

    /// Buy one of a shop slot (0x083). Live only.
    private void BuyShopItem(byte shopSlot)
    {
        _bridge?.BuyItem(shopSlot, 1);
        GD.Print($"[action] buy shop slot {shopSlot}");
    }

    /// Step 1 of selling: appraise an inventory item (0x084). The reply (0x03D) fills SellAppraisePrice
    /// and the HUD shows a confirm prompt; Enter there sends 0x085. Live only.
    private void SellItemCmd(ushort itemId, byte invSlot, uint qty)
    {
        var ws = ActiveState;
        if (ws is null || qty == 0) return;
        ws.SellAppraisePrice = -1;          // clear any stale appraisal before requesting a new one
        ws.PendingSellItemId = itemId;
        ws.PendingSellQty = qty;
        ws.PendingSellSlot = invSlot;
        _bridge?.SellItemRequest(qty, itemId, invSlot);
        GD.Print($"[shop] appraise sell item#{itemId} x{qty} (slot {invSlot})");
    }

    /// Confirm the pending appraised sale (0x085) and clear the prompt.
    private void ConfirmSellCmd()
    {
        var ws = ActiveState;
        if (ws is null) return;
        _bridge?.ConfirmSell();
        GD.Print($"[shop] confirm sell item#{ws.PendingSellItemId} x{ws.PendingSellQty} for {ws.SellAppraisePrice * (long)ws.PendingSellQty}g");
        ClearSellPrompt(ws);
    }

    /// Dismiss the sell-confirm prompt without selling (no 0x085 sent).
    private static void ClearSellPrompt(XiHeadless.Game.WorldState ws)
    {
        ws.SellAppraisePrice = -1;
        ws.PendingSellItemId = 0;
        ws.PendingSellQty = 0;
        ws.PendingSellSlot = 0;
    }

    /// Close an open shop: clear the list and release the NPC event so we're free to move again.
    private void CloseShop()
    {
        var ws = ActiveState;
        if (ws is null) return;
        ws.Shop.Clear();
        if (ws.EventActive) EndCurrentEvent(ws);
    }

    /// Open a menu by name for offline screenshots (VELLICHOR_MENU=main|magic|items|status|equipment).
    private void OpenDemoMenu(string name)
    {
        if (_menus is null || _menuCtx is null) return;
        if (name == "gearsets") SaveGearSetCmd(1); // demo: capture the seeded gear so Set 1 shows a count
        if (name == "rebind") // demo the capture hint (delay so the HUD exists before we set the hint)
        { GetTree().CreateTimer(1.0).Timeout += () => BeginRebindCmd(Vellichor.Controls.GameAction.Magic); return; }
        if (name is "sellconfirm" or "hud" or "follow" or "autorun") return; // HUD-only demos: no menu
        MenuPanelFor(name);
    }

    private void MenuPanelFor(string name)
    {
        var ctx = _menuCtx!;
        Vellichor.UI.Menus.MenuPanel panel = name.ToLowerInvariant() switch
        {
            "magic" => new Vellichor.UI.Menus.MagicMenu(ctx),
            "subtarget" => new Vellichor.UI.Menus.SubTargetMenu(ctx, 1, "Cure"),
            "abilities" => new Vellichor.UI.Menus.AbilitiesMenu(ctx),
            "weaponskills" or "ws" => new Vellichor.UI.Menus.WeaponSkillsMenu(ctx),
            "items" => new Vellichor.UI.Menus.ItemsMenu(ctx),
            "bags" => new Vellichor.UI.Menus.ContainersMenu(ctx),
            "itemaction" => new Vellichor.UI.Menus.ItemActionMenu(ctx, 4096, 0, 1, 12, "Fire Crystal"),
            "gearsets" => new Vellichor.UI.Menus.GearSetsMenu(ctx),
            "party" => new Vellichor.UI.Menus.PartyMenu(ctx),
            "emotes" => new Vellichor.UI.Menus.EmotesMenu(ctx),
            "config" => new Vellichor.UI.Menus.ConfigMenu(ctx),
            "settings" => new Vellichor.UI.Menus.SettingsMenu(ctx),
            "widescan" => new Vellichor.UI.Menus.WidescanMenu(ctx),
            "trade" => new Vellichor.UI.Menus.TradeMenu(ctx),
            "delivery" => new Vellichor.UI.Menus.DeliveryMenu(ctx),
            "bazaar" => new Vellichor.UI.Menus.BazaarMenu(ctx),
            "jobchange" => new Vellichor.UI.Menus.JobChangeMenu(ctx),
            "macros" => new Vellichor.UI.Menus.MacrosMenu(ctx),
            "auction" => new Vellichor.UI.Menus.AuctionMenu(ctx),
            "search" => new Vellichor.UI.Menus.SearchMenu(ctx),
            "autotrans" => new Vellichor.UI.Menus.AutoTranslateMenu(ctx),
            "recast" => new Vellichor.UI.Menus.RecastMenu(ctx),
            "mounts" => new Vellichor.UI.Menus.MountsMenu(ctx),
            "synth" => new Vellichor.UI.Menus.SynthesisMenu(ctx),
            "conquest" => new Vellichor.UI.Menus.ConquestMenu(ctx),
            "gathering" => new Vellichor.UI.Menus.GatheringMenu(ctx),
            "worldmap" => new Vellichor.UI.Menus.WorldMapMenu(ctx),
            "worldregion" => new Vellichor.UI.Menus.WorldMapMenu(ctx, 0),
            "settingsearch" => new Vellichor.UI.Menus.SettingsSearchMenu(ctx, "chat"),
            "synthmat" => new Vellichor.UI.Menus.SynthesisMenu(ctx, 4098, 12),
            "autotranscat" => new Vellichor.UI.Menus.AutoTranslateCategoryMenu(ctx, 31, "Job Abilities"),
            "ahbrowse" => new Vellichor.UI.Menus.AuctionBrowseMenu(ctx),
            "merits" => new Vellichor.UI.Menus.MeritsMenu(ctx),
            "death" => new Vellichor.UI.Menus.DeathMenu(ctx),
            "meritcat" => new Vellichor.UI.Menus.MeritsMenu(ctx, "Attributes"),
            "jobpoints" => new Vellichor.UI.Menus.JobPointsMenu(ctx),
            "jobpointjob" => new Vellichor.UI.Menus.JobPointsMenu(ctx, 1),
            "ahcat" => new Vellichor.UI.Menus.AuctionCategoryMenu(ctx, 38, "Ores"),
            "ahitem" => new Vellichor.UI.Menus.AuctionItemMenu(ctx, 643, false),
            "linkshell" => new Vellichor.UI.Menus.LinkshellMenu(ctx),
            "effects" => new Vellichor.UI.Menus.StatusEffectsMenu(ctx),
            "shop" => new Vellichor.UI.Menus.ShopMenu(ctx),
            "sell" => new Vellichor.UI.Menus.SellMenu(ctx),
            "status" => new Vellichor.UI.Menus.StatusMenu(ctx),
            "keyitems" => new Vellichor.UI.Menus.KeyItemsMenu(ctx),
            "currencies" => new Vellichor.UI.Menus.CurrenciesMenu(ctx),
            "pool" => new Vellichor.UI.Menus.TreasurePoolMenu(ctx),
            "guild" => new Vellichor.UI.Menus.GuildShopMenu(ctx),
            "roe" => new Vellichor.UI.Menus.RoeMenu(ctx),
            "equipment" => new Vellichor.UI.Menus.EquipmentMenu(ctx),
            // Sub-menus you normally reach by picking a row in the menu above them. They are listed here so
            // the offline sweep covers every menu class, not just the ones with a top-level entry point.
            "slotequip" => new Vellichor.UI.Menus.SlotEquipMenu(ctx, 4),
            "gearsetaction" => new Vellichor.UI.Menus.GearSetActionMenu(ctx, 1),
            "movetarget" => new Vellichor.UI.Menus.MoveTargetMenu(ctx, 0, 1, 12, "Fire Crystal"),
            "poolaction" => new Vellichor.UI.Menus.PoolActionMenu(ctx, 0, "Fire Crystal"),
            "tradeoffer" => new Vellichor.UI.Menus.TradeOfferMenu(ctx),
            "ahsell" => new Vellichor.UI.Menus.AuctionSellMenu(ctx),
            "ahbid" => new Vellichor.UI.Menus.AuctionBidMenu(ctx),
            "ahprice" => new Vellichor.UI.Menus.AuctionPriceMenu(ctx, "Iron Ore", true, (_, _) => { }),
            "searchjob" => new Vellichor.UI.Menus.SearchJobMenu(ctx, new Vellichor.Net.SearchClient.Query()),
            "searchlevel" => new Vellichor.UI.Menus.SearchLevelMenu(ctx, new Vellichor.Net.SearchClient.Query()),
            "settingscat" => new Vellichor.UI.Menus.SettingsCategoryMenu(ctx, "graphics"),
            _ => new Vellichor.UI.Menus.MainMenu(ctx),
        };
        _menus!.Open(panel);
    }

    /// Create the menu system once (loads the static game tables, builds the manager + shared context).
    private void EnsureMenus()
    {
        if (_menus is not null) return;
        Vellichor.UI.Menus.GameData.Load(ProjectSettings.GlobalizePath("res://data"));
        // Auto-translate tokens: decode them out of incoming chat and encode {Phrase} on the way out.
        Vellichor.Net.AutoTranslate.Load(ProjectSettings.GlobalizePath("res://data"));
        XiHeadless.Game.PacketParsers.ChatTextDecoder = raw => Vellichor.Net.AutoTranslate.Decode(raw);
        Vellichor.Controls.KeyBindings.Load();
        Vellichor.Controls.GearSets.Load();
        _menus = new Vellichor.UI.Menus.MenuManager();
        AddChild(_menus);
        _menuCtx = new Vellichor.UI.Menus.MenuContext
        {
            State = () => ActiveState,
            CastSpell = CastSpell,
            CastSpellOn = CastSpellOn,
            UseAbility = UseAbility,
            UseWeaponskill = UseWeaponskill,
            UseItem = UseItem,
            DropItem = (c, s, q) => { _bridge?.DropItem(c, s, q); GD.Print($"[item] drop c{c} s{s} x{q}"); },
            MoveItem = (fc, fs, tc, q) => { _bridge?.MoveItem(fc, fs, tc, q); GD.Print($"[item] move c{fc}s{fs} -> c{tc} x{q}"); },
            SortBag = c => { _bridge?.SortContainer(c); GD.Print($"[item] sort bag c{c}"); },
            EquipGear = EquipGear,
            SaveGearSet = SaveGearSetCmd,
            EquipGearSet = EquipGearSetCmd,
            LockstyleSet = LockstyleSetCmd,
            LockstyleOff = LockstyleOffCmd,
            BuyItem = BuyShopItem,
            SellItem = SellItemCmd,
            CloseShop = CloseShop,
            InviteTarget = InvitePartyTarget,
            LeaveParty = LeavePartyCmd,
            CancelBuff = id => { _bridge?.CancelBuff(id); GD.Print($"[buff] cancel #{id}"); },
            DoEmote = DoEmoteCmd,
            DoJobEmote = DoJobEmoteCmd,
            Sit = SitCmd,
            Widescan = () => { _bridge?.RequestWidescan(); GD.Print("[widescan] sweep requested"); },
            TradeRequest = () =>
            {
                if (ActiveState is { } ts && ts.CurrentTargetId != 0 && ts.Entities.TryGetValue(ts.CurrentTargetId, out var tte))
                { _bridge?.TradeRequest(tte.Id, tte.Index); GD.Print($"[trade] request -> {tte.Name}"); }
            },
            BazaarBrowse = () =>
            {
                if (ActiveState is { } bs && bs.CurrentTargetId != 0 && bs.Entities.TryGetValue(bs.CurrentTargetId, out var bte))
                { bs.BazaarList.Clear(); _bridge?.BazaarBrowse(bte.Id, bte.Index); GD.Print($"[bazaar] browse {bte.Name}"); }
            },
            BazaarBuy = slot => { _bridge?.BazaarBuy(slot, 1); GD.Print($"[bazaar] buy slot {slot}"); },
            BazaarOpen = () => { _bridge?.BazaarOpen(); GD.Print("[bazaar] open own"); },
            BazaarClose = () => { _bridge?.BazaarClose(); GD.Print("[bazaar] close own"); },
            AuctionOpen = () => { _bridge?.AuctionOpen(); _bridge?.AuctionSalesStatus(); GD.Print("[auction] open + sales status"); },
            AuctionBid = (id, price, stack) => { _bridge?.AuctionBid(id, price, stack); GD.Print($"[auction] bid item {id} @ {price}g stack={stack}"); },
            AuctionSell = (slot, price, stack) => { _bridge?.AuctionSell(slot, price, stack); GD.Print($"[auction] sell slot {slot} @ {price}g stack={stack}"); },
            AuctionCancel = slot => { _bridge?.AuctionCancel(slot); GD.Print($"[auction] cancel listing {slot}"); },
            InsertChat = t => _hud?.InsertChat(t),
            Synthesize = (crystal, cslot, mats) =>
            {
                var st = ActiveState;
                if (st is not null) st.SynthInProgress = true;
                _bridge?.Synthesize(crystal, cslot, mats);
                GD.Print($"[synth] crystal {crystal} slot {cslot} + {mats.Length} material(s)");
            },
            FishCast = () =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.FishCast(st.MyId, st.MyIndex); GD.Print("[fish] cast"); }
            },
            FishingAction = mode =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.FishingAction(st.MyId, st.MyIndex, mode); GD.Print($"[fish] mode {mode}"); }
            },
            Dig = () =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.Dig(st.MyId, st.MyIndex); GD.Print("[dig] attempt"); }
            },
            Mount = mid =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.Mount(st.MyId, st.MyIndex, mid); GD.Print($"[mount] summon {mid}"); }
            },
            Dismount = () =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.Dismount(st.MyId, st.MyIndex); GD.Print("[mount] dismount"); }
            },
            Homepoint = () =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.Homepoint(st.MyId, st.MyIndex); GD.Print("[death] homepoint"); }
            },
            RespondRaise = accept =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.RespondRaise(st.MyId, st.MyIndex, accept); GD.Print($"[death] raise {(accept ? "accept" : "reject")}"); }
            },
            RespondTractor = accept =>
            {
                var st = ActiveState;
                if (st is not null) { _bridge?.RespondTractor(st.MyId, st.MyIndex, accept); GD.Print($"[death] tractor {(accept ? "accept" : "reject")}"); }
            },
            RunSearch = q => StartSearch(q),
            SearchResults = () => { lock (_searchResults) return new System.Collections.Generic.List<Vellichor.Net.SearchResult>(_searchResults); },
            SearchStatus = () => _searchStatus,
            AhBrowse = cat => RunAhQuery($"category {cat}", c =>
            {
                var rows = c.AuctionBrowse(cat);
                lock (_ahItems) { _ahItems.Clear(); _ahItems.AddRange(rows); }
                return $"{rows.Count} item(s)";
            }),
            AhHistory = (id, stack) => RunAhQuery("history", c =>
            {
                var sales = c.AuctionHistory(id, stack);
                lock (_ahSales) { _ahSales.Clear(); _ahSales.AddRange(sales); }
                return $"{sales.Count} sale(s)";
            }),
            AhItems = () => { lock (_ahItems) return new System.Collections.Generic.List<Vellichor.Net.AuctionListing>(_ahItems); },
            AhSales = () => { lock (_ahSales) return new System.Collections.Generic.List<Vellichor.Net.AuctionSale>(_ahSales); },
            AhStatus = () => _ahStatus,
            SpendMerit = (id, raise) => { _bridge?.SpendMerit(id, raise); GD.Print($"[merit] {(raise ? "raise" : "lower")} {id}"); },
            SetMeritMode = limit => { _bridge?.SetMeritMode(limit); GD.Print($"[merit] mode {(limit ? "limit points" : "experience")}"); },
            SpendJobPoint = id => { _bridge?.SpendJobPoint(id); GD.Print($"[jp] spend on {id}"); },
            RequestJobPoints = () => { _bridge?.RequestJobPoints(); GD.Print("[jp] request tables"); },
            RunMacro = (p, sl) => RunMacro(p, sl),
            ChangeJob = (mj, sj) => { _bridge?.ChangeJob(mj, sj); GD.Print($"[job] change to {mj}/{sj}"); },
            GuildRequest = sell => { if (sell) _bridge?.GuildRequestSellList(); else _bridge?.GuildRequestBuyList(); GD.Print($"[guild] request {(sell ? "sell" : "buy")} list"); },
            GuildTrade = (item, slot, qty, buying) =>
            {
                if (buying) _bridge?.GuildBuy(item, slot, qty); else _bridge?.GuildSell(item, slot, qty);
                GD.Print($"[guild] {(buying ? "buy" : "sell")} item {item} x{qty} slot {slot}");
            },
            PoolLot = (slot, lot) =>
            {
                if (lot) _bridge?.LotPoolItem(slot); else _bridge?.PassPoolItem(slot);
                GD.Print($"[pool] {(lot ? "lot" : "pass")} on slot {slot}");
            },
            Delivery = c => { _bridge?.DeliveryCommand(c); GD.Print($"[delivery] command 0x{c:X2}"); },
            DeliverySlot = (c, slot) => { _bridge?.DeliveryCommand(c, 0, slot); GD.Print($"[delivery] command 0x{c:X2} slot {slot}"); },
            EquipLinkshell = (slot, cont, on) => { _bridge?.EquipLinkshell(slot, cont, on); GD.Print($"[linkshell] {(on ? "equip" : "unequip")} slot {slot}"); },
            TradeRespond = k => { _bridge?.TradeRespond(k); GD.Print($"[trade] respond kind={k}"); },
            // The trade slot comes from what the SERVER has confirmed we put up (0x025 fills TradeMine),
            // not from a local counter. A counter drifts the moment an offer is refused, and it has no way
            // to know the real state of the window; the first free slot in TradeMine always does.
            TradeOffer = (id, slot, qty) =>
            {
                if (ActiveState is not { } ts) return;
                int free = System.Array.FindIndex(ts.TradeMine, t => t.Item == 0);
                if (free < 0) { GD.Print("[trade] all eight trade slots are full"); return; }
                _bridge?.TradeOffer(qty, id, slot, (byte)free);
                GD.Print($"[trade] offer item#{id} x{qty} -> trade slot {free}");
            },
            BeginRebind = BeginRebindCmd,
            ResetKeybinds = () => { Vellichor.Controls.KeyBindings.ResetDefaults(); GD.Print("[config] keybinds reset"); },
            EditHud = () => _hud?.ToggleHudEdit(),
            CycleWindowSize = () =>
            {
                var cur = DisplayServer.WindowGetSize();
                var p = Vellichor.Controls.ClientSettings.SizePresets;
                int i = System.Array.FindIndex(p, v => v.X == cur.X && v.Y == cur.Y);
                var next = p[(i + 1) % p.Length];
                DisplayServer.WindowSetSize(next);
                Vellichor.Controls.ClientSettings.SetInt(Vellichor.Controls.ClientSettings.KeyWindowW, next.X);
                Vellichor.Controls.ClientSettings.SetInt(Vellichor.Controls.ClientSettings.KeyWindowH, next.Y);
                GD.Print($"[settings] window size {next.X}x{next.Y}");
            },
            CycleWindowMode = () =>
            {
                int m = (Vellichor.Controls.ClientSettings.GetInt(Vellichor.Controls.ClientSettings.KeyWindowMode, 0) + 1) % 3;
                Vellichor.Controls.ClientSettings.SetInt(Vellichor.Controls.ClientSettings.KeyWindowMode, m);
                Vellichor.Controls.ClientSettings.ApplyWindow();
                GD.Print($"[settings] window mode {Vellichor.Controls.ClientSettings.ModeNames[m]}");
            },
            ResetHud = () => { _hud?.ResetHudLayout(); GD.Print("[config] HUD layout reset"); },
            Logout = () => RequestQuit("menu logout"),
            Manager = _menus,
        };
    }

    /// C: /check the current target — arm the con-capture fields, then send 0x0DD. The reply fills
    /// WorldState.ConMobLevel/ConDifficulty (shown on the HUD target line).
    private void CheckTarget()
    {
        var ws = ActiveState;
        if (_bridge is null || ws is null || ws.CurrentTargetId == 0) return;
        if (!ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) return;
        ws.ConTargetId = te.Id; ws.ConDifficulty = -1; ws.ConMobLevel = 0;
        _bridge.SendCheck(te.Id, te.Index);
        GD.Print($"[action] /check {te.Name}");
    }

    private Render.SkyDriver? _sky;
    private bool _engaged;
    private bool _enterWasDown;
    private bool _shopAutoOpened;
    private bool _autoEngaged;

    /// The currently-targeted NPC (allegiance 2-4 = town/quest NPC, doors, etc.), or null. Used for Talk.
    private XiHeadless.Game.Entity? TargetedNpc(XiHeadless.Game.WorldState ws)
    {
        if (ws.CurrentTargetId == 0 || !ws.Entities.TryGetValue(ws.CurrentTargetId, out var e)) return null;
        return e.Allegiance is >= 2 and <= 4 ? e : null;
    }

    /// Release the active NPC event/cutscene (0x05B end) so the client isn't stuck in it.
    private void EndCurrentEvent(XiHeadless.Game.WorldState ws)
    {
        _bridge?.EndEvent(ws.EventNpcId, ws.EventNpcIndex, ws.EventId);
        GD.Print($"[action] end event #{ws.EventId}");
    }
    private uint _followId;      // when set, the player continuously walks toward this entity (/follow)
    private bool _autoRun;       // toggle: simulate holding forward until cancelled or S is pressed
    private bool _liveMenuOpened;          // VELLICHOR_MENU in a LIVE session, opened once in zone
    private double _lastEngageTry = -99;   // throttles auto-engage retries until the server confirms
    private bool _walkMode;      // toggle: walk (slow + wlk clip) instead of run

    /// Toggle /follow on the current target. Following tracks the entity's position each tick; any manual
    /// move key or the target leaving cancels it.
    private void ToggleFollow()
    {
        var ws = ActiveState;
        if (ws is null) return;
        if (_followId != 0) { _followId = 0; GD.Print("[move] follow off"); return; }
        if (ws.CurrentTargetId == 0 || !ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) return;
        _followId = te.Id;
        GD.Print($"[move] follow {te.Name} (0x{te.Id:X})");
    }

    private Vector3? _navTarget; // when set, the player auto-walks toward this Godot position (auto-approach)

    /// R: toggle auto-attack on the current target by sending the 0x01A engage/disengage action. Live only.
    private void ToggleEngage()
    {
        var ws = ActiveState;
        if (_bridge is null || ws is null || ws.CurrentTargetId == 0) return;
        if (!ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) return;
        _engaged = !_engaged;
        _bridge.EngageTarget(te.Id, te.Index, _engaged);
        GD.Print($"[action] {(_engaged ? "engage" : "disengage")} {te.Name} (0x{te.Id:X})");
    }

    /// Fire a ranged attack at the current target (0x01A category Shoot). Requires a ranged weapon
    /// equipped and a target; the server enforces range/ammo/recast. Live only.
    private void RangedAttack()
    {
        var ws = ActiveState;
        if (_bridge is null || ws is null || ws.CurrentTargetId == 0) return;
        if (!ws.MyLook.Known || ws.MyLook.Ranged == 0) { GD.Print("[action] ranged attack: no ranged weapon equipped"); return; }
        if (!ws.Entities.TryGetValue(ws.CurrentTargetId, out var te)) return;
        _bridge.SendAction(Vellichor.Net.EntityBridge.ActShoot, te.Id, te.Index, 0);
        GD.Print($"[action] ranged attack {te.Name} (0x{te.Id:X})");
    }

    /// Tab targeting: advance CurrentTargetId to the next entity ordered by distance from the player
    /// (wrapping around). Skips self; picks the nearest when nothing is targeted yet.
    private void CycleTarget()
    {
        var ws = ActiveState;
        if (ws is null) return;
        XiHeadless.Game.Entity[] ents;
        try { ents = System.Linq.Enumerable.ToArray(ws.Entities.Values); } catch { return; }
        var origin = _playerBody?.Position ?? SelfToGodot(ws);
        var ordered = System.Linq.Enumerable.ToList(System.Linq.Enumerable.OrderBy(
            System.Linq.Enumerable.Where(ents, en => string.IsNullOrEmpty(ws.MyName) || en.Name != ws.MyName),
            en => new Vector3(-en.X, EntityRenderer.YSign * en.Y, en.Z).DistanceTo(origin)));
        if (ordered.Count == 0) return;
        int cur = ordered.FindIndex(en => en.Id == ws.CurrentTargetId);
        var next = ordered[(cur + 1) % ordered.Count];
        ws.CurrentTargetId = next.Id;
        GD.Print($"[target] {next.Name} ({next.Id})");
    }

    /// Left-click targeting: set CurrentTargetId to the on-screen entity nearest the cursor (within a
    /// pixel threshold). The HUD reads CurrentTargetId to show the target's name + HP.
    private void TargetNearestTo(Vector2 screen)
    {
        var ws = ActiveState;
        if (ws is null || _cam is null) return;
        XiHeadless.Game.Entity[] ents;
        try { ents = System.Linq.Enumerable.ToArray(ws.Entities.Values); } catch { return; }
        uint best = 0; float bestD = 48f; // px
        foreach (var en in ents)
        {
            if (!string.IsNullOrEmpty(ws.MyName) && en.Name == ws.MyName) continue;
            var wp = new Vector3(-en.X, EntityRenderer.YSign * en.Y, en.Z) + new Vector3(0, 1f, 0);
            if (_cam.IsPositionBehind(wp)) continue;
            float d = _cam.UnprojectPosition(wp).DistanceTo(screen);
            if (d < bestD) { bestD = d; best = en.Id; }
        }
        if (best != 0) { ws.CurrentTargetId = best; GD.Print($"[target] {best}"); }
    }

    /// <summary>
    /// (Re)builds the rendered zone for a server zone id. id &lt; 0 uses the default zone.
    /// Unmapped ids fall back to the default but are logged so the catalog can be filled in.
    /// </summary>
    private void LoadZoneById(int zoneId)
    {
        bool isChange = _loadedZone != int.MinValue && _loadedZone != zoneId;
        _loadedZone = zoneId; // remember the REQUESTED id so we don't reload every frame
        int useId = zoneId >= 0 ? zoneId : ZoneCatalog.DefaultZoneId;
        string name = ZoneCatalog.NameFor(useId) ?? $"zone {useId}";
        // The curtain hides the frame where the old zone is freed and the new one is not yet placed. Only on
        // a real change: the first load happens behind the harness startup anyway.
        ulong swapStart = Time.GetTicksUsec();
        if (isChange) _loading?.Begin(name);

        // zone id -> zone_data file id (client formula) -> ROM path (FTABLE, repack-proof).
        string? full = _dat?.ResolveFileId(ZoneCatalog.FileIdFor(useId));
        if (full is null || !System.IO.File.Exists(full))
        {
            GD.Print($"[zone] id {zoneId} ({name}) -> file id {ZoneCatalog.FileIdFor(useId)} did not resolve to a DAT — placeholder.");
            _cam!.Position = new Vector3(0, 3, 8);
            LoadPlaceholder();
            return;
        }

        // Free any previously-built zone (live zone change) before rebuilding.
        _zoneNode?.QueueFree();
        _water?.QueueFree();

        var zone = ZoneLoader.Load(full, out string report, out Aabb b);
        AddChild(zone);
        _zoneNode = zone;
        // Collider build (merging every mesh's faces into one ConcavePolygonShape3D) dominates load time for
        // dense zones (8000+ instances) yet isn't needed for the zone to be VISIBLE — defer it so the new zone
        // renders immediately (fast perceived zoning), and collision fills in a frame later. Spawn Y falls back
        // to the server position until then.
        Callable.From(() => BuildColliders(zone)).CallDeferred();
        _zoneBounds = b;
        // The zone carries its own per-hour sky table; hand it to the driver so the sky is the game's and
        // not an approximation. A zone without one falls back to the generic curve.
        if (_sky is not null)
        {
            try
            {
                var keys = Vellichor.Dat.ZoneLighting.Decode(System.IO.File.ReadAllBytes(full));
                _sky.SetZoneLighting(keys);
                if (keys.Count > 0) GD.Print($"[sky] zone {useId} carries {keys.Count} lighting keys");
            }
            catch (System.Exception e) { GD.Print($"[sky] zone {useId} lighting: {e.GetType().Name}"); _sky.SetZoneLighting(null); }
        }
        GD.Print($"Zone: [{useId} {name}] {report}");
        // Re-ground the player and lift the curtain now that the new geometry exists.
        _pendingGroundSnap = 2;
        _map?.SetZone(b, $"{name}  ({useId})");
        _loading?.Release((Time.GetTicksUsec() - swapStart) / 1000.0);

        // Water plane: the DAT has no ground under rivers/ponds, so drop a translucent plane near
        // the low point — it shows through no-ground regions as water, occluded by higher terrain.
        // It's a single-level approximation, so it floods zones whose real water isn't one flat
        // level (or a char standing at the zone floor); VELLICHOR_NOWATER skips it.
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_NOWATER") == null)
        {
            var wc = b.GetCenter();
            _water = new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(b.Size.X, b.Size.Z) },
                Position = new Vector3(wc.X, b.Position.Y + 3f, wc.Z),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.12f, 0.26f, 0.38f, 0.78f),
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    Metallic = 0.7f, Roughness = 0.06f,   // smooth+metallic -> reflects the sky (reads as water)
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                },
            };
            AddChild(_water);
        }

        var c = b.GetCenter();
        if (System.Environment.GetEnvironmentVariable("VELLICHOR_GROUND") != null)
        {
            _cam!.Position = new Vector3(c.X, b.Position.Y + b.Size.Y + 45, c.Z + 90);
            _cam.RotationDegrees = new Vector3(-22, 0, 0);
        }
        else
        {
            _cam!.Position = new Vector3(c.X, b.Position.Y + b.Size.Y + 80, c.Z + 80);
            _cam.RotationDegrees = new Vector3(-40, 0, 0);
        }
    }

    public override void _Process(double delta)
    {
        // Background graceful-logout finished (window close) -> now quit on the main thread.
        if (_readyToQuit) { GD.Print("[live] logged out cleanly."); HardExit(); return; }

        // World: the server-reported zone id drives geometry, entities stream in, and the local
        // character is player-controlled with a follow camera. Works for live (_bridge.State) and
        // offline (_localState) alike.
        if (_pendingGroundSnap > 0 && --_pendingGroundSnap == 0) SettlePlayerOnGround();
        PerfTick(delta);
        // VELLICHOR_MAP=1 opens the zone map once the zone and player exist, for offline capture.
        if (_mapDemo && _map is not null && _playerBody is not null && !_map.Visible)
        {
            _mapDemo = false;
            string? bad = _map.CoordSelfTest();
            GD.Print(bad is null ? "[maptest] PASS flag coordinates round-trip at every zoom and pan"
                                 : $"[maptest] FAIL {bad}");
            _map.Toggle();
        }
        if (_hotbarTest) HotbarSelfTest();
        WalkTestTick();
        HoldClipTick();
        CloseUpTick();
        SwingTestTick();
        ZoneTestTick();
        NpcTestTick();
        FxTestTick();
        TotTestTick();
        if (_skyTest && _sky is not null && ActiveState is not null) { _skyTest = false; SkySelfTest(); }

        var ws = ActiveState;
        if (ws is not null)
        {
            int zid = ws.ZoneId;
            if (zid > 0 && zid != _loadedZone) LoadZoneById(zid);
            _entityRenderer?.Update(ws, GetProcessDeltaTime());
            _sky?.Update(ws);
            ZoneMessageTick(ws);

            // In-world HUD: create once we're in world, update every frame (headless-observe skips it unless
            // VELLICHOR_LIVEPLAY asks for the full play loop so the HUD + character can be captured live).
            if (!_autoMode || _livePlay)
            {
                if (_hud is null)
                {
                    _hud = new Vellichor.UI.GameHud();
                    _hud.OnSend = (mode, msg) => _bridge?.SendChat(mode, msg); // live send (flagged for test)
                    _hud.OnTell = (name, msg) => _bridge?.SendTell(name, msg); // /tell name msg
                    _hud.OnLogout = () => RequestQuit("logout button");
                    // The hotbar fires the same RunMacro the Ctrl/Alt number keys do, so a slot behaves
                    // identically whether it is clicked or keyed.
                    _hud.RunMacro = (palette, slot) => RunMacro(palette, slot);
                    _hud.OnTargetEntity = id => { if (ActiveState is { } gs) { gs.CurrentTargetId = id; GD.Print($"[target] party member 0x{id:X}"); } };
                    AddChild(_hud);
                    if (_dat is not null) _hud.SetBuffIcons(Vellichor.Dat.StatusIcons.LoadSheet(_dat));
                    EnsureMenus();
                    if (System.Environment.GetEnvironmentVariable("VELLICHOR_HUDEDIT") == "1")
                        Callable.From(() => _hud!.ToggleHudEdit()).CallDeferred(); // demo: show edit handles once HUD exists
                    // Load Windower/Ashita addons from addons/ + plugins/ once we're in world (opt-in via
                    // VELLICHOR_ADDONS=1 so normal sessions aren't affected by dropped-in addons until asked).
                    if (_addons is null && System.Environment.GetEnvironmentVariable("VELLICHOR_ADDONS") == "1")
                    {
                        _addons = new Vellichor.Addon.AddonLoader(() => ActiveState);
                        // Wire packet injection: outgoing -> the connection, incoming -> the parser dispatch.
                        Vellichor.Addon.AddonBridge.InjectOutgoing = (id, data) => _bridge?.InjectRaw(data);
                        Vellichor.Addon.AddonBridge.InjectIncoming = (id, data) =>
                        { if (ActiveState is { } gs) XiHeadless.Game.PacketParsers.Dispatch(id, data, gs); };
                        Vellichor.Addon.AddonBridge.Equip = (es, invs, bag) => _bridge?.EquipItem((byte)es, (byte)invs, (byte)bag);
                        // windower.chat.input goes through the same line parser a typed command uses, so
                        // /p, /sh, /l and auto-translate tokens behave identically for addons and humans.
                        Vellichor.Addon.AddonBridge.ChatInput = line => RunMacroLine(line);
                        int loaded = _addons.LoadAll();
                        GD.Print($"[addon] loader: {loaded} addon(s) active");
                    }
                }
                _hud.Update(ws, _playerBody?.Position ?? SelfToGodot(ws));
                _addons?.Tick(); // run each addon's prerender handlers this frame
                if (ActiveState is { } addonWs) AddonLifecycle(addonWs);
                // Enter (edge-detected): release an active event, else talk to a targeted NPC, else open chat.
                bool enterDown = Input.IsKeyPressed(Key.Enter);
                if (enterDown && !_enterWasDown && !_hud.ChatFocused && _menus?.AnyOpen != true)
                {
                    if (ws.SellConfirmReady) ConfirmSellCmd(); // sell-confirm prompt
                    else if (ws.EventActive) EndCurrentEvent(ws);
                    else if (TargetedNpc(ws) is { } npc) { _bridge?.TalkTo(npc.Id, npc.Index); GD.Print($"[action] talk to {npc.Name}"); }
                    else _hud.FocusChat();
                }
                _enterWasDown = enterDown;
                // Auto-open the shop menu when a vendor's list arrives (talking to a shop NPC populates Shop).
                if (ws.Shop.Count > 0 && _menus?.AnyOpen != true && !_shopAutoOpened)
                { _menus?.Open(new Vellichor.UI.Menus.ShopMenu(_menuCtx!)); _shopAutoOpened = true; }
                else if (ws.Shop.Count == 0) _shopAutoOpened = false;
            }

            // Diagnose entity streaming: log the live entity count every ~2s (interactive only).
            if (!_autoMode && _bridge is not null)
            {
                _entLogAccum += delta;
                if (_entLogAccum >= 2.0)
                {
                    _entLogAccum = 0;
                    GD.Print($"[live] fps={Engine.GetFramesPerSecond()} entities={ws.Entities.Count} rendered={_entityRenderer?.Rendered ?? 0} zone={ws.ZoneId} moving={ws.Moving}");
                }
            }
        }

        // Headless auto mode: observe for a fixed window, then graceful logout + quit.
        // Interactive mode logs out on window close instead (see _Notification).
        if (_autoMode && _bridge is not null)
        {
            int prev = (int)_liveElapsed;
            _liveElapsed += delta;
            if ((int)_liveElapsed != prev)
            {
                var wsd = _bridge.State;
                string looks = "";
                if (wsd is not null)
                {
                    try
                    {
                        int shown = 0;
                        foreach (var e in System.Linq.Enumerable.ToArray(wsd.Entities.Values))
                        {
                            if (!e.Look.Known || shown >= 4) continue;
                            looks += e.Look.Type == 0
                                ? $" [{e.Name}:mob model={e.Look.ModelId}]"
                                : $" [{e.Name}:eq race={e.Look.Race} body={e.Look.Body}]";
                            shown++;
                        }
                    }
                    catch { }
                }
                // Diagnostics for the two live-only reports: chat reception + known-spell bitmap.
                int chatN = 0, spellBits = 0; string lastChat = "";
                if (wsd is not null)
                {
                    try { chatN = wsd.ChatLog.Count; if (chatN > 0) { var l = wsd.ChatLog[^1]; lastChat = $"[{l.Kind}]{l.Sender}:{l.Message}"; } } catch { }
                    foreach (var by in wsd.KnownSpellBits) spellBits += System.Numerics.BitOperations.PopCount(by);
                }
                // Player height, in game, once a second. The vertical is the thing that goes wrong out here
                // and the only readout that catches it climbing is one taken while actually walking around.
                string ground = "n/a";
                if (_playerBody is { } pb)
                {
                    bool hit = GroundYAt(pb.Position.X, pb.Position.Z, pb.Position.Y, out var gY);
                    float camGap = _cam is null ? -1f : _cam.Position.DistanceTo(pb.Position + new Vector3(0, 1.2f, 0));
                    ground = $"bodyY={pb.Position.Y:0.0} ground={(hit ? gY.ToString("0.0") : "MISS")} " +
                             $"camDist={camGap:0.00}/{_camDist:0.0} hour={(wsd?.GameTimeKnown == true ? (wsd.VanaHour).ToString("0.0") : "?")}";
                }
                GD.Print($"[live] t={(int)_liveElapsed}s  entities={wsd?.Entities.Count ?? 0}  rendered={_entityRenderer?.Rendered ?? 0}  chat={chatN} (last: {lastChat})  knownSpells={spellBits}  {ground}  looks:{looks}");

                // One-time character-state dump. Gated on InventoryReady, not just vitals: 0x061 lands about
                // seven seconds before the item burst finishes, so dumping on vitals alone reported inv=0 for
                // a character that actually had 98 items. 0x01D (ITEM_SAME, "listing finished") is the
                // server's own end-of-listing signal, which is exactly the question being asked here.
                if (!_liveDumped && wsd is not null && wsd.MaxHp > 0 && wsd.InventoryReady)
                {
                    _liveDumped = true;
                    int inv = 0; var items = new System.Collections.Generic.List<string>();
                    try { foreach (var kv in wsd.Inventory) if (kv.Value != 0 && kv.Key.container == 0 && kv.Key.slot != 0) { inv++; if (items.Count < 8) items.Add($"s{kv.Key.slot}:#{kv.Value}x{(wsd.InventoryQty.TryGetValue(kv.Key, out var q) ? q : 1)}"); } } catch { }
                    int eq = 0; var eqs = new System.Collections.Generic.List<string>();
                    for (int s = 0; s < 16; s++) { var id = wsd.EquippedItemId(s); if (id != 0) { eq++; eqs.Add($"{s}:#{id}"); } }
                    GD.Print($"[live-state] {wsd.MyName} job={wsd.MainJob}/{wsd.MainJobLevel} sub={wsd.SubJob}/{wsd.SubJobLevel} gil={wsd.Gil} hp={wsd.Hp}/{wsd.MaxHp} mp={wsd.Mp}/{wsd.MaxMp} tp={wsd.Tp} inv={inv} equipped={eq} spells={spellBits}");
                    GD.Print($"[live-state] inv: {string.Join(" ", items)}");
                    GD.Print($"[live-state] equip: {string.Join(" ", eqs)}");
                }

                // VELLICHOR_HOUR in a LIVE session, so the sky can be put in daylight for inspection instead
                // of whatever hour Vana'diel happens to be in. It only moves the CLOCK the sky reads; no
                // gameplay state is touched and nothing is sent to the server.
                if (wsd is not null
                    && int.TryParse(System.Environment.GetEnvironmentVariable("VELLICHOR_HOUR"), out var liveHour))
                {
                    wsd.GameTime = (uint)(liveHour * 144);
                    wsd.GameTimeRecvMs = wsd.NowMs;
                    wsd.GameTimeKnown = true;
                }

                // Open a menu against LIVE server data. VELLICHOR_MENU was only wired into the offline
                // block, so every menu had been verified against demo state and never against what the
                // server actually sends.
                if (!_liveMenuOpened && _liveDumped
                    && System.Environment.GetEnvironmentVariable("VELLICHOR_MENU") is { Length: > 0 } liveMenu)
                {
                    _liveMenuOpened = true;
                    OpenDemoMenu(liveMenu);
                    GD.Print($"[live-menu] opened '{liveMenu}' against live state");
                }

                // Combat validation hook: VELLICHOR_AUTOENGAGE targets the nearest mob a few seconds after
                // zone-in, /checks it, and engages — so a headless run exercises the 0x01A action send and the
                // damage/HP-bar feedback live (no interactive input).
                if (_liveElapsed > 6 && wsd is not null
                    && System.Environment.GetEnvironmentVariable("VELLICHOR_AUTOENGAGE") is not null)
                {
                    XiHeadless.Game.Entity? mob = null; float bd = 1e9f;
                    try
                    {
                        foreach (var e in System.Linq.Enumerable.ToArray(wsd.Entities.Values))
                        {
                            if (e.Id == wsd.MyId || !e.IsMob) continue;
                            // Once engaged, stay on the mob we picked instead of re-choosing the nearest.
                            if (_autoEngaged && e.Id != wsd.CurrentTargetId) continue;
                            float d = new Vector3(e.X - wsd.X, e.Y - wsd.Y, e.Z - wsd.Z).Length();
                            if (d < bd) { bd = d; mob = e; }
                        }
                    }
                    catch { }
                    if (mob is { } m)
                    {
                        wsd.CurrentTargetId = m.Id;
                        // Keep facing it every tick. Mobs move, and the server drops the attack with
                        // "Unable to see <target>." the moment loc.p.rotation stops pointing at it.
                        wsd.FaceEntity(m.Id);
                        // Keep closing while engaged too. Engaging once and standing still meant the mob
                        // wandered out of the server's melee range and the swings simply stopped: one run
                        // engaged at 2y and landed 9 action packets, the next engaged at 4y and landed none.
                        // Walk into melee and stay there; swings need contact range even though engaging
                        // does not.
                        _navTarget = bd > 2.5f ? new Vector3(-m.X, EntityRenderer.YSign * m.Y, m.Z) : null;

                        // Engaged is what the SERVER says (0x037 status 1), not what we sent. Engage range is
                        // 30y (player_controller.cpp), but the request is refused with "You must wait longer
                        // to perform that action." while the weapon delay from the last swing is still
                        // running, and treating the send as success meant that refusal was never retried:
                        // the character stood next to the mob doing nothing for the whole session.
                        bool engagedNow = _autoEngaged || wsd.ServerStatus == 1;
                        if (engagedNow && !_autoEngaged)
                        {
                            _autoEngaged = true;
                            wsd.ConTargetId = m.Id; wsd.ConDifficulty = -1;
                            _bridge.SendCheck(m.Id, m.Index);   // /check once, after the engage has taken
                            GD.Print($"[autoengage] ENGAGED '{m.Name}' (0x{m.Id:X}) at {bd:0}y, server status={wsd.ServerStatus}");
                        }
                        else if (!engagedNow && bd < 25f && _liveElapsed - _lastEngageTry > 1.5)
                        {
                            _lastEngageTry = _liveElapsed;
                            _autoEngaged = false;
                            wsd.FaceEntity(m.Id);
                            _bridge.EngageTarget(m.Id, wsd.TargidOf(m.Id), true);
                            GD.Print($"[autoengage] engage request -> '{m.Name}' (0x{m.Id:X}) at {bd:0}y (status={wsd.ServerStatus})");
                        }
                    }
                }
            }
            if (!_liveLoggingOut && _liveElapsed >= _liveDuration)
            {
                _liveLoggingOut = true;
                if (_shot is not null) { GetViewport().GetTexture().GetImage().SavePng(_shot); GD.Print($"saved -> {_shot}"); }
                // Disengage before logging out — the server refuses a graceful logout while in combat (would
                // leave a stuck session). Harmless if we weren't engaged.
                if (_autoEngaged && _bridge.State is { CurrentTargetId: var tid and not 0 } st
                    && st.Entities.TryGetValue(tid, out var te)) _bridge.EngageTarget(te.Id, te.Index, false);
                GD.Print($"[live] observe done: {_bridge.Status}; entities={_bridge.State?.Entities.Count ?? 0}. graceful logout (~40s)...");
                _bridge.Shutdown();
                GD.Print("[live] logged out cleanly.");
                GetTree().Quit();
            }
            return;
        }

        // Screenshot-and-quit for offline zone views + UI captures (VELLICHOR_SHOT, non-auto).
        if (_shot is null) return;
        if (++_frames < _shotFrame) return;
        var img = GetViewport()?.GetTexture()?.GetImage();
        if (img is null) { if (_frames < _shotFrame + 120) return; GD.Print("screenshot: viewport image unavailable"); GetTree().Quit(); return; }
        img.SavePng(_shot);
        GD.Print($"saved screenshot -> {_shot}");
        GetTree().Quit();
    }

    /// Physics tick: player movement + collision (MoveAndSlide) runs here so it's stable against the
    /// zone colliders. Camera follow is applied in the same call.
    public override void _PhysicsProcess(double delta)
    {
        var ws = ActiveState;
        if (ws is not null && _zoneNode is not null) ControlAndFollow(ws, delta);
    }

    /// Interactive mode sets AutoAcceptQuit=false so a window close comes here first: if we're in
    /// world, run the graceful ~40s logout (0x0E7) before quitting so the session isn't left stale.
    public override void _Notification(int what)
    {
        if (what == (int)NotificationWMCloseRequest) RequestQuit("window close");
    }

    /// Register terminal-signal handlers so Ctrl+C / SIGTERM / SIGHUP (and terminal close) also run
    /// the graceful logout + clean exit instead of coreCLR's default termination (which hits the
    /// Godot static-destructor abort and skips logout). ctx.Cancel stops the default; we defer the
    /// actual quit to the main thread via _readyToQuit so no Godot API is touched off-thread.
    private void RegisterSignals()
    {
        foreach (var sig in new[] { System.Runtime.InteropServices.PosixSignal.SIGINT,
                                    System.Runtime.InteropServices.PosixSignal.SIGTERM,
                                    System.Runtime.InteropServices.PosixSignal.SIGHUP })
        {
            System.Runtime.InteropServices.PosixSignalRegistration.Create(sig, ctx =>
            {
                ctx.Cancel = true;
                RequestQuit(ctx.Signal.ToString());
            });
        }
    }

    /// Single quit path (window close / Cmd+Q / signal): run the ~40s graceful logout off-thread,
    /// then _Process hard-exits when it's done. Idempotent.
    private void RequestQuit(string reason)
    {
        if (_quitting) return;
        _quitting = true;
        if (_bridge is { InWorld: true })
        {
            GD.Print($"[live] {reason} -> graceful logout (~40s); exits when done…");
            _hud?.StartLogoutCountdown(40); // on-screen countdown so the terminal isn't needed
            System.Threading.Tasks.Task.Run(() => { try { _bridge.Shutdown(); } catch { } _readyToQuit = true; });
        }
        else _readyToQuit = true; // nothing to log out — hard-exit next frame
    }

    /// Godot(.NET) on macOS aborts during C++ static-destructor teardown when a RENDERING session
    /// with background threads exits (`std::mutex::lock` throws `system_error` in __cxa_finalize) —
    /// that's the "Godot quit unexpectedly" dialog. The graceful logout has already completed by the
    /// time we call this, so terminate immediately with SIGKILL to skip the racy teardown entirely.
    private static void HardExit() => OS.Kill(OS.GetProcessId());

    private void LoadZone(System.Collections.Generic.IEnumerable<MeshData> meshes)
    {
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.7f, 0.7f, 0.72f) };
        foreach (var m in meshes)
            AddChild(ZoneRenderer.BuildMesh(m, mat));
    }

    /// First-run: no install auto-detected, so ask the user to point at their FINAL FANTASY XI folder.
    /// The chosen path is validated, saved to settings (via InstallLocator), and used to init the archive.
    private void PromptForInstall()
    {
        var dlg = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            Title = "Select your FINAL FANTASY XI installation folder",
            Size = new Vector2I(820, 560),
            Unresizable = false,
        };
        AddChild(dlg);
        dlg.DirSelected += dir =>
        {
            if (!Vellichor.Dat.InstallLocator.IsValidInstall(dir))
            {
                GD.PrintErr($"[install] '{dir}' has no ROM/VTABLE data — pick the FFXI folder that contains ROM/.");
                dlg.Popup(); // re-prompt
                return;
            }
            Vellichor.Dat.InstallLocator.SaveConfiguredPath(dir);
            _corpusDir = dir;
            _dat = new Vellichor.Dat.DatArchive(_corpusDir);
            GD.Print($"[install] FFXI data set: {_corpusDir} (saved to {Vellichor.Dat.InstallLocator.SettingsPath})");
            dlg.QueueFree();
        };
        dlg.Canceled += () => GD.PrintErr("[install] No installation selected — asset loading is disabled until one is set.");
        dlg.PopupCentered();
    }

    private void LoadPlaceholder()
    {
        // A unit cube as MeshData — exercises the exact ArrayMesh path real meshes will use.
        float[] p =
        {
            -1,-1,-1,  1,-1,-1,  1,1,-1,  -1,1,-1,
            -1,-1, 1,  1,-1, 1,  1,1, 1,  -1,1, 1,
        };
        int[] idx =
        {
            0,1,2, 0,2,3,  5,4,7, 5,7,6,  4,0,3, 4,3,7,
            1,5,6, 1,6,2,  3,2,6, 3,6,7,  4,5,1, 4,1,0,
        };
        LoadZone(new[] { new MeshData { Positions = p, Indices = idx } });
    }
}
