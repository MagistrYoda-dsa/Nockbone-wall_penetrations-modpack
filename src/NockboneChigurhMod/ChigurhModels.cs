using System;
using UnityEngine;

namespace NockboneChigurhMod;

public static class ChigurhModels
{
    private static GameObject _hiddenContainer;

    private static Transform GetContainer()
    {
        if (_hiddenContainer == null)
        {
            // Keep container INACTIVE so template prefabs inside it stay hidden from scene,
            // while each prefab GameObject itself has activeSelf == true!
            // That way Object.Instantiate(prefab) ALWAYS spawns an ACTIVE, VISIBLE model!
            _hiddenContainer = new GameObject("Chigurh_PrefabContainer");
            _hiddenContainer.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(_hiddenContainer);
        }
        return _hiddenContainer.transform;
    }

    /// <summary>
    /// 100% custom Anton Chigurh Remington 11-87 Suppressed Shotgun (No Country for Old Men).
    /// Classic dark walnut stock & smooth forend, blued semi-auto receiver (no picatinny rail or shell saddle),
    /// long blued barrel + tubular magazine, and iconic oversized matte-black cylindrical suppressor.
    /// Coordinate space matches Nockbone: +Z forward, +Y up, +X right, Socket_HandGrip at (0,0,0).
    /// </summary>
    public static GameObject BuildMovieRemington1187(Material baseMat)
    {
        var root = new GameObject("Chigurh_Remington1187_Model");
        root.transform.SetParent(GetContainer(), false);
        root.SetActive(true);

        var matWalnut = CreateTexturedMat(baseMat, CreateWoodTexture(), new Color(0.88f, 0.80f, 0.72f), 0.32f, 0.04f);
        var matRubber = CreateMat(baseMat, new Color(0.08f, 0.08f, 0.09f), 0.20f, 0.05f);
        var matBlued = CreateTexturedMat(baseMat, CreateMetalTexture(0.14f, 0.15f, 0.18f), Color.white, 0.55f, 0.82f);
        var matBolt = CreateTexturedMat(baseMat, CreateMetalTexture(0.62f, 0.64f, 0.68f), Color.white, 0.72f, 0.90f);
        var matSuppressor = CreateTexturedMat(baseMat, CreateMetalTexture(0.085f, 0.09f, 0.095f), Color.white, 0.26f, 0.62f);
        var matSuppressorRing = CreateMat(baseMat, new Color(0.18f, 0.19f, 0.21f), 0.45f, 0.80f);
        var matBore = CreateMat(baseMat, new Color(0.01f, 0.01f, 0.01f), 0.05f, 0.1f);

        // --- Classic Dark Walnut Buttstock ---
        // Angled semi-pistol grip wrist right at Socket_HandGrip (0,0,0)
        CreatePrim(PrimitiveType.Cube, root.transform, "Stock_Wrist",
            new Vector3(0f, -0.015f, -0.025f), Quaternion.Euler(24f, 0f, 0f),
            new Vector3(0.036f, 0.052f, 0.115f), matWalnut);
        // Main walnut stock body
        CreatePrim(PrimitiveType.Cube, root.transform, "Stock_Main",
            new Vector3(0f, -0.038f, -0.175f), Quaternion.Euler(7f, 0f, 0f),
            new Vector3(0.040f, 0.095f, 0.245f), matWalnut);
        // Stock top comb taper
        CreatePrim(PrimitiveType.Cube, root.transform, "Stock_Comb",
            new Vector3(0f, 0.002f, -0.170f), Quaternion.Euler(4f, 0f, 0f),
            new Vector3(0.032f, 0.026f, 0.225f), matWalnut);
        // Black rubber buttpad
        CreatePrim(PrimitiveType.Cube, root.transform, "Stock_Buttpad",
            new Vector3(0f, -0.048f, -0.302f), Quaternion.Euler(6f, 0f, 0f),
            new Vector3(0.041f, 0.104f, 0.018f), matRubber);

        // --- Blued Steel Remington 11-87 Semi-Auto Receiver ---
        CreatePrim(PrimitiveType.Cube, root.transform, "Receiver_Main",
            new Vector3(0f, 0.026f, 0.115f), Quaternion.identity,
            new Vector3(0.040f, 0.064f, 0.205f), matBlued);
        // Rounded top receiver curve
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Receiver_Top",
            new Vector3(0f, 0.054f, 0.115f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.039f, 0.102f, 0.030f), matBlued);
        // Polished chrome-steel bolt / ejection port on right side
        CreatePrim(PrimitiveType.Cube, root.transform, "Receiver_Bolt",
            new Vector3(0.018f, 0.035f, 0.135f), Quaternion.identity,
            new Vector3(0.008f, 0.022f, 0.082f), matBolt);
        // Charging handle
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Bolt_Handle",
            new Vector3(0.029f, 0.034f, 0.118f), Quaternion.Euler(0f, 0f, 90f),
            new Vector3(0.009f, 0.014f, 0.009f), matBolt);
        // Trigger guard & curved trigger
        CreatePrim(PrimitiveType.Cube, root.transform, "TriggerGuard_Bottom",
            new Vector3(0f, -0.024f, 0.060f), Quaternion.identity,
            new Vector3(0.014f, 0.006f, 0.058f), matBlued);
        CreatePrim(PrimitiveType.Cube, root.transform, "TriggerGuard_Front",
            new Vector3(0f, -0.010f, 0.088f), Quaternion.Euler(15f, 0f, 0f),
            new Vector3(0.014f, 0.030f, 0.006f), matBlued);
        CreatePrim(PrimitiveType.Cube, root.transform, "Trigger",
            new Vector3(0f, -0.009f, 0.056f), Quaternion.Euler(-22f, 0f, 0f),
            new Vector3(0.006f, 0.024f, 0.008f), matBolt);

        // --- Smooth Dark Walnut Semi-Auto Forend (classic Remington 11-87) ---
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Forend_Wood",
            new Vector3(0f, 0.016f, 0.345f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.044f, 0.132f, 0.048f), matWalnut);
        CreatePrim(PrimitiveType.Cube, root.transform, "Forend_TopFlat",
            new Vector3(0f, 0.030f, 0.345f), Quaternion.identity,
            new Vector3(0.038f, 0.020f, 0.258f), matWalnut);
        // Magazine cap at front of forend
        CreatePrim(PrimitiveType.Cylinder, root.transform, "MagCap",
            new Vector3(0f, 0.016f, 0.495f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.030f, 0.024f, 0.030f), matBlued);

        // --- Long Blued Barrel & Underbarrel Tube ---
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Barrel",
            new Vector3(0f, 0.046f, 0.430f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.025f, 0.220f, 0.025f), matBlued);
        // Ventilated rib along top of barrel (classic Remington 11-87 look!)
        CreatePrim(PrimitiveType.Cube, root.transform, "Barrel_Rib",
            new Vector3(0f, 0.062f, 0.425f), Quaternion.identity,
            new Vector3(0.009f, 0.007f, 0.425f), matBlued);
        // Underbarrel tubular magazine extension
        CreatePrim(PrimitiveType.Cylinder, root.transform, "MagTube",
            new Vector3(0f, 0.016f, 0.560f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.026f, 0.070f, 0.026f), matBlued);
        // Barrel-to-tube clamp
        CreatePrim(PrimitiveType.Cube, root.transform, "Barrel_Clamp",
            new Vector3(0f, 0.031f, 0.585f), Quaternion.identity,
            new Vector3(0.030f, 0.044f, 0.018f), matBlued);

        // --- ICONIC ANTON CHIGURH OVERSIZED MATTE-BLACK SUPPRESSOR ---
        // Rear threaded adapter collar
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Suppressor_Adapter",
            new Vector3(0f, 0.046f, 0.655f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.044f, 0.024f, 0.044f), matSuppressorRing);
        // Massive thick matte-black suppressor canister (~6.4cm diameter, 27cm long!)
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Suppressor_Canister",
            new Vector3(0f, 0.046f, 0.805f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.064f, 0.138f, 0.064f), matSuppressor);
        // Subtle weld seam rings along suppressor body
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Suppressor_Weld1",
            new Vector3(0f, 0.046f, 0.720f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.0655f, 0.004f, 0.0655f), matSuppressorRing);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Suppressor_Weld2",
            new Vector3(0f, 0.046f, 0.890f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.0655f, 0.004f, 0.0655f), matSuppressorRing);
        // Front machined endcap & dark bore
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Suppressor_Endcap",
            new Vector3(0f, 0.046f, 0.946f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.058f, 0.008f, 0.058f), matSuppressorRing);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Suppressor_Bore",
            new Vector3(0f, 0.046f, 0.953f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.022f, 0.003f, 0.022f), matBore);

        // --- Nockbone Sockets ---
        var sockets = new GameObject("Chigurh1187_Sockets");
        sockets.transform.SetParent(root.transform, false);
        CreateSocket(sockets.transform, "Socket_HandGrip", new Vector3(0f, 0f, 0f));
        CreateSocket(sockets.transform, "Socket_SupportHand", new Vector3(0f, 0.012f, 0.345f));
        CreateSocket(sockets.transform, "Socket_Muzzle", new Vector3(0f, 0.046f, 0.962f));
        CreateSocket(sockets.transform, "Socket_Eject", new Vector3(0.024f, 0.036f, 0.135f));
        CreateSocket(sockets.transform, "Socket_SightLine", new Vector3(0f, 0.072f, 0.145f));

        return root;
    }

    /// <summary>
    /// 100% custom Anton Chigurh Pneumatic Captive Bolt Stunner + Olive-Green Compressed Air Tank & Hose.
    /// Designed so BOTH the steel stunner in the right hand AND the olive air cylinder + curved black hose
    /// are clearly visible in First-Person, Spawn Preview turntable, Third-Person, and WorldItem!
    /// </summary>
    public static GameObject BuildMovieCaptiveBolt(Material baseMat)
    {
        var root = new GameObject("Chigurh_CaptiveBolt_Model");
        root.transform.SetParent(GetContainer(), false);
        root.SetActive(true);

        var matSteel = CreateTexturedMat(baseMat, CreateMetalTexture(0.55f, 0.58f, 0.62f), Color.white, 0.65f, 0.85f);
        var matDarkSteel = CreateTexturedMat(baseMat, CreateMetalTexture(0.16f, 0.17f, 0.19f), Color.white, 0.42f, 0.78f);
        var matTank = CreateTexturedMat(baseMat, CreateTankTexture(), Color.white, 0.35f, 0.45f);
        var matBrass = CreateMat(baseMat, new Color(0.80f, 0.64f, 0.24f), 0.72f, 0.88f);
        var matRed = CreateMat(baseMat, new Color(0.68f, 0.14f, 0.12f), 0.35f, 0.25f);
        var matGaugeFace = CreateMat(baseMat, new Color(0.94f, 0.94f, 0.90f), 0.6f, 0.05f);
        var matHose = CreateMat(baseMat, new Color(0.07f, 0.07f, 0.08f), 0.18f, 0.05f);

        // --- Right-Hand Pneumatic Captive Bolt Stunner (handpiece) ---
        // Ergonomic grip centered at Socket_HandGrip (0,0,0)
        CreatePrim(PrimitiveType.Cube, root.transform, "Stunner_Grip",
            new Vector3(0f, -0.020f, 0.005f), Quaternion.Euler(16f, 0f, 0f),
            new Vector3(0.032f, 0.095f, 0.044f), matDarkSteel);
        // Pneumatic trigger lever
        CreatePrim(PrimitiveType.Cube, root.transform, "Stunner_Trigger",
            new Vector3(0f, 0.012f, 0.038f), Quaternion.Euler(-15f, 0f, 0f),
            new Vector3(0.012f, 0.028f, 0.014f), matSteel);
        // Heavy machined brushed-steel cylinder barrel
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Stunner_Cylinder",
            new Vector3(0f, 0.048f, 0.105f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.052f, 0.125f, 0.052f), matSteel);
        // Machined knurled grip bands on barrel
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Stunner_BandRear",
            new Vector3(0f, 0.048f, 0.005f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.056f, 0.018f, 0.056f), matDarkSteel);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Stunner_BandFront",
            new Vector3(0f, 0.048f, 0.215f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.056f, 0.018f, 0.056f), matDarkSteel);
        // Muzzle nozzle & solid dark-steel captive bolt rod protruding at tip
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Stunner_Nozzle",
            new Vector3(0f, 0.048f, 0.242f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.036f, 0.016f, 0.036f), matDarkSteel);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Stunner_CaptiveBolt",
            new Vector3(0f, 0.048f, 0.268f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.014f, 0.028f, 0.014f), matSteel);
        // Brass quick-disconnect air fitting at rear of stunner
        CreatePrim(PrimitiveType.Cylinder, root.transform, "Stunner_BrassFitting",
            new Vector3(0f, 0.048f, -0.032f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.024f, 0.020f, 0.024f), matBrass);

        // --- Olive-Green Steel Compressed Air Tank (positioned cleanly on left side so it's visible in FPS & Preview!) ---
        Vector3 tankCenter = new Vector3(-0.22f, -0.10f, 0.03f);
        Quaternion tankTilt = Quaternion.Euler(6f, 0f, 8f);
        // Main steel air cylinder
        CreatePrim(PrimitiveType.Cylinder, root.transform, "AirTank_Cylinder",
            tankCenter, tankTilt,
            new Vector3(0.140f, 0.195f, 0.140f), matTank);
        // Domed top shoulder & rounded base
        CreatePrim(PrimitiveType.Sphere, root.transform, "AirTank_DomeTop",
            tankCenter + new Vector3(-0.024f, 0.185f, 0.018f), Quaternion.identity,
            new Vector3(0.138f, 0.105f, 0.138f), matTank);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "AirTank_BaseFoot",
            tankCenter + new Vector3(0.026f, -0.195f, -0.020f), tankTilt,
            new Vector3(0.148f, 0.016f, 0.148f), matDarkSteel);
        // Brass neck & regulator valve assembly on top of tank
        Vector3 valveTop = tankCenter + new Vector3(-0.032f, 0.255f, 0.024f);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "AirTank_BrassNeck",
            valveTop, tankTilt,
            new Vector3(0.034f, 0.036f, 0.034f), matBrass);
        // Red shutoff handwheel
        CreatePrim(PrimitiveType.Cylinder, root.transform, "AirTank_RedWheel",
            valveTop + new Vector3(-0.005f, 0.036f, 0.004f), tankTilt,
            new Vector3(0.068f, 0.009f, 0.068f), matRed);
        // Brass side regulator & pressure gauge facing player
        Vector3 gaugePos = valveTop + new Vector3(0.042f, 0.004f, 0.010f);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "AirTank_GaugeBody",
            gaugePos, Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.044f, 0.014f, 0.044f), matBrass);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "AirTank_GaugeDial",
            gaugePos + new Vector3(0f, 0f, -0.015f), Quaternion.Euler(90f, 0f, 0f),
            new Vector3(0.036f, 0.003f, 0.036f), matGaugeFace);
        // Steel carrying handle arch beside valve
        CreatePrim(PrimitiveType.Cube, root.transform, "AirTank_Handle",
            valveTop + new Vector3(-0.048f, 0.010f, 0f), tankTilt,
            new Vector3(0.012f, 0.065f, 0.018f), matDarkSteel);

        // --- Smooth Flexible Black Rubber Air Hose (Bezier curve from stunner rear to tank regulator) ---
        Vector3 p0 = new Vector3(0f, 0.048f, -0.050f);
        Vector3 p1 = new Vector3(-0.04f, -0.06f, -0.14f);
        Vector3 p2 = new Vector3(-0.14f, 0.02f, -0.12f);
        Vector3 p3 = valveTop + new Vector3(0.024f, 0.004f, -0.005f);
        const int segs = 14;
        for (int i = 0; i < segs; i++)
        {
            float t0 = (float)i / segs;
            float t1 = (float)(i + 1) / segs;
            Vector3 a = Bezier(p0, p1, p2, p3, t0);
            Vector3 b = Bezier(p0, p1, p2, p3, t1);
            Vector3 mid = (a + b) * 0.5f;
            float dist = Vector3.Distance(a, b);
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, (b - a).normalized);
            CreatePrim(PrimitiveType.Cylinder, root.transform, $"AirHose_{i}",
                mid, rot, new Vector3(0.015f, dist * 0.58f, 0.015f), matHose);
        }

        // --- Nockbone Sockets ---
        var sockets = new GameObject("ChigurhBolt_Sockets");
        sockets.transform.SetParent(root.transform, false);
        CreateSocket(sockets.transform, "Socket_HandGrip", new Vector3(0f, 0f, 0f));
        CreateSocket(sockets.transform, "Socket_Muzzle", new Vector3(0f, 0.048f, 0.295f));
        CreateSocket(sockets.transform, "Socket_SightLine", new Vector3(0f, 0.088f, 0.06f));

        return root;
    }

    /// <summary>
    /// 100% custom Peltor ComTac / Sordin-style Active Tactical Headset 3D model.
    /// Olive-drab sculpted earcups, gel ear cushions, padded leather headband arch,
    /// twin steel adjustment wires, ambient pickup mics, volume buttons, green active LED & boom mic.
    /// </summary>
    public static GameObject BuildActiveHeadsetModel(Material baseMat)
    {
        var root = new GameObject("Tactical_ActiveHeadset_Model");
        root.transform.SetParent(GetContainer(), false);
        root.SetActive(true);

        var matOlive = CreateTexturedMat(baseMat, CreateMetalTexture(0.24f, 0.28f, 0.19f), Color.white, 0.28f, 0.15f);
        var matRubber = CreateMat(baseMat, new Color(0.08f, 0.08f, 0.09f), 0.18f, 0.05f);
        var matLeather = CreateMat(baseMat, new Color(0.13f, 0.12f, 0.11f), 0.26f, 0.04f);
        var matSteel = CreateMat(baseMat, new Color(0.68f, 0.70f, 0.74f), 0.72f, 0.88f);
        var matMesh = CreateMat(baseMat, new Color(0.16f, 0.17f, 0.18f), 0.15f, 0.35f);
        var matLed = CreateMat(baseMat, new Color(0.16f, 0.94f, 0.34f), 0.90f, 0.0f);

        // --- Curved Padded Leather Headband Arch (9 smooth segments across X-Y plane) ---
        const int archSegs = 9;
        for (int i = 0; i < archSegs; i++)
        {
            float t = (i + 0.5f) / archSegs;
            float ang = Mathf.Lerp(-68f, 68f, t) * Mathf.Deg2Rad;
            float x = MathF.Sin(ang) * 0.096f;
            float y = 0.092f + MathF.Cos(ang) * 0.088f;
            Quaternion rot = Quaternion.Euler(0f, 0f, -ang * Mathf.Rad2Deg);
            CreatePrim(PrimitiveType.Cube, root.transform, $"Headband_{i}",
                new Vector3(x, y, 0f), rot,
                new Vector3(0.032f, 0.015f, 0.036f), matLeather);
        }

        // --- Left & Right Steel Yoke Wire Sliders + Sculpted Olive ComTac Earcups ---
        for (int side = -1; side <= 1; side += 2)
        {
            string s = side < 0 ? "L" : "R";

            // Twin stainless-steel adjustment wires connecting headband ends to earcup pivots
            CreatePrim(PrimitiveType.Cylinder, root.transform, $"WireFront_{s}",
                new Vector3(side * 0.094f, 0.068f, 0.013f), Quaternion.Euler(0f, 0f, side * 12f),
                new Vector3(0.0045f, 0.038f, 0.0045f), matSteel);
            CreatePrim(PrimitiveType.Cylinder, root.transform, $"WireRear_{s}",
                new Vector3(side * 0.094f, 0.068f, -0.013f), Quaternion.Euler(0f, 0f, side * 12f),
                new Vector3(0.0045f, 0.038f, 0.0045f), matSteel);

            // Pivot clamp housing
            CreatePrim(PrimitiveType.Cube, root.transform, $"Pivot_{s}",
                new Vector3(side * 0.096f, 0.098f, 0f), Quaternion.identity,
                new Vector3(0.018f, 0.022f, 0.034f), matRubber);

            // Outer sculpted olive-drab ComTac earcup shell (lower-profile tactical bevel!)
            CreatePrim(PrimitiveType.Sphere, root.transform, $"CupOuter_{s}",
                new Vector3(side * 0.096f, 0.008f, 0f), Quaternion.identity,
                new Vector3(0.056f, 0.106f, 0.086f), matOlive);
            CreatePrim(PrimitiveType.Cube, root.transform, $"CupBatteryBay_{s}",
                new Vector3(side * 0.114f, 0.012f, -0.006f), Quaternion.identity,
                new Vector3(0.022f, 0.066f, 0.050f), matOlive);

            // Soft matte-black gel ear cushion ring on inner face
            CreatePrim(PrimitiveType.Cylinder, root.transform, $"GelCushion_{s}",
                new Vector3(side * 0.072f, 0.008f, 0f), Quaternion.Euler(0f, 0f, 90f),
                new Vector3(0.086f, 0.014f, 0.076f), matRubber);

            // Forward-facing active ambient stereo microphone grille
            CreatePrim(PrimitiveType.Cylinder, root.transform, $"AmbientMic_{s}",
                new Vector3(side * 0.112f, 0.014f, 0.036f), Quaternion.Euler(90f, 0f, 0f),
                new Vector3(0.018f, 0.012f, 0.018f), matMesh);
        }

        // Right earcup rubberized +/- electronic volume buttons & active green LED
        CreatePrim(PrimitiveType.Cube, root.transform, "VolBtn_Up",
            new Vector3(0.126f, 0.022f, 0.004f), Quaternion.identity,
            new Vector3(0.008f, 0.013f, 0.016f), matRubber);
        CreatePrim(PrimitiveType.Cube, root.transform, "VolBtn_Down",
            new Vector3(0.126f, 0.000f, 0.004f), Quaternion.identity,
            new Vector3(0.008f, 0.013f, 0.016f), matRubber);
        CreatePrim(PrimitiveType.Sphere, root.transform, "Active_LED",
            new Vector3(0.126f, 0.038f, 0.008f), Quaternion.identity,
            new Vector3(0.008f, 0.008f, 0.008f), matLed);

        // Left earcup flexible tactical boom microphone + foam windscreen
        CreatePrim(PrimitiveType.Cylinder, root.transform, "BoomArm_Base",
            new Vector3(-0.106f, -0.018f, 0.044f), Quaternion.Euler(76f, 18f, 0f),
            new Vector3(0.006f, 0.048f, 0.006f), matRubber);
        CreatePrim(PrimitiveType.Cylinder, root.transform, "BoomArm_Tip",
            new Vector3(-0.076f, -0.032f, 0.095f), Quaternion.Euler(84f, 52f, 0f),
            new Vector3(0.0055f, 0.035f, 0.0055f), matRubber);
        CreatePrim(PrimitiveType.Sphere, root.transform, "BoomMic_Foam",
            new Vector3(-0.046f, -0.036f, 0.114f), Quaternion.identity,
            new Vector3(0.018f, 0.018f, 0.028f), matMesh);

        // --- Nockbone Socket ---
        var sockets = new GameObject("ActiveHeadset_Sockets");
        sockets.transform.SetParent(root.transform, false);
        CreateSocket(sockets.transform, "Socket_HandGrip", new Vector3(0f, 0.01f, 0f));

        return root;
    }

    /// <summary>
    /// 100% custom ESS Crossbow / Oakley M-Frame Tactical Ballistic Shooting Glasses 3D model.
    /// Matte-black aerodynamic wrap-around brow frame, high-contrast glossy amber polycarbonate lenses,
    /// rubberized nosepiece bridge & swept ballistic side temples.
    /// </summary>
    public static GameObject BuildTacticalGlassesModel(Material baseMat)
    {
        var root = new GameObject("Tactical_ShootingGlasses_Model");
        root.transform.SetParent(GetContainer(), false);
        root.SetActive(true);

        var matFrame = CreateMat(baseMat, new Color(0.075f, 0.080f, 0.088f), 0.34f, 0.12f);
        var matRubber = CreateMat(baseMat, new Color(0.12f, 0.12f, 0.13f), 0.16f, 0.04f);
        var matAmberLens = CreateMat(baseMat, new Color(0.95f, 0.64f, 0.10f), 0.94f, 0.28f);
        var matAccent = CreateMat(baseMat, new Color(0.76f, 0.78f, 0.82f), 0.78f, 0.88f);

        // --- Contoured Matte-Black Upper Brow Frame (3 angled wrap-around segments) ---
        CreatePrim(PrimitiveType.Cube, root.transform, "Brow_Center",
            new Vector3(0f, 0.026f, 0.058f), Quaternion.identity,
            new Vector3(0.044f, 0.010f, 0.010f), matFrame);
        CreatePrim(PrimitiveType.Cube, root.transform, "Brow_Left",
            new Vector3(-0.044f, 0.025f, 0.048f), Quaternion.Euler(0f, -20f, 0f),
            new Vector3(0.056f, 0.011f, 0.010f), matFrame);
        CreatePrim(PrimitiveType.Cube, root.transform, "Brow_Right",
            new Vector3(0.044f, 0.025f, 0.048f), Quaternion.Euler(0f, 20f, 0f),
            new Vector3(0.056f, 0.011f, 0.010f), matFrame);

        // --- High-Contrast Amber Ballistic Lenses (wrap-around twin shield halves) ---
        CreatePrim(PrimitiveType.Cube, root.transform, "Lens_Left",
            new Vector3(-0.036f, 0.002f, 0.047f), Quaternion.Euler(6f, -18f, -4f),
            new Vector3(0.062f, 0.042f, 0.0045f), matAmberLens);
        CreatePrim(PrimitiveType.Cube, root.transform, "Lens_Right",
            new Vector3(0.036f, 0.002f, 0.047f), Quaternion.Euler(6f, 18f, 4f),
            new Vector3(0.062f, 0.042f, 0.0045f), matAmberLens);
        // Center lens shield join over bridge
        CreatePrim(PrimitiveType.Cube, root.transform, "Lens_BridgeShield",
            new Vector3(0f, 0.013f, 0.056f), Quaternion.Euler(5f, 0f, 0f),
            new Vector3(0.024f, 0.022f, 0.0045f), matAmberLens);

        // --- Rubberized Tactical Nosepiece Bridge & Pads ---
        CreatePrim(PrimitiveType.Cube, root.transform, "Nose_Arch",
            new Vector3(0f, 0.004f, 0.052f), Quaternion.identity,
            new Vector3(0.014f, 0.012f, 0.012f), matRubber);
        CreatePrim(PrimitiveType.Cube, root.transform, "NosePad_L",
            new Vector3(-0.009f, -0.008f, 0.049f), Quaternion.Euler(0f, 0f, -18f),
            new Vector3(0.007f, 0.018f, 0.011f), matRubber);
        CreatePrim(PrimitiveType.Cube, root.transform, "NosePad_R",
            new Vector3(0.009f, -0.008f, 0.049f), Quaternion.Euler(0f, 0f, 18f),
            new Vector3(0.007f, 0.018f, 0.011f), matRubber);

        // --- Left & Right Swept Ballistic Temples (Arms) + Metallic Hinge Accents ---
        for (int side = -1; side <= 1; side += 2)
        {
            string s = side < 0 ? "L" : "R";
            // Corner hinge block + tiny metallic logo strip
            CreatePrim(PrimitiveType.Cube, root.transform, $"Hinge_{s}",
                new Vector3(side * 0.072f, 0.020f, 0.034f), Quaternion.Euler(0f, side * 10f, 0f),
                new Vector3(0.011f, 0.014f, 0.018f), matFrame);
            CreatePrim(PrimitiveType.Cube, root.transform, $"Accent_{s}",
                new Vector3(side * 0.076f, 0.020f, 0.022f), Quaternion.identity,
                new Vector3(0.003f, 0.006f, 0.014f), matAccent);

            // Straight ballistic temple arm extending rearward
            CreatePrim(PrimitiveType.Cube, root.transform, $"TempleMain_{s}",
                new Vector3(side * 0.073f, 0.018f, -0.022f), Quaternion.Euler(0f, side * -3f, 0f),
                new Vector3(0.007f, 0.011f, 0.106f), matFrame);

            // Downward-curved rubberized ear-grip tip
            CreatePrim(PrimitiveType.Cube, root.transform, $"EarTip_{s}",
                new Vector3(side * 0.070f, 0.006f, -0.086f), Quaternion.Euler(28f, side * -8f, 0f),
                new Vector3(0.007f, 0.009f, 0.036f), matRubber);
        }

        // --- Nockbone Socket ---
        var sockets = new GameObject("TacticalGlasses_Sockets");
        sockets.transform.SetParent(root.transform, false);
        CreateSocket(sockets.transform, "Socket_HandGrip", new Vector3(0f, 0f, 0f));

        return root;
    }

    /// <summary>
    /// 100% custom SAM-style Tactical Orthopedic Splint 3D model (orange foam-padded aluminum splint,
    /// matte slate backing, dual Velcro straps with metal buckles & medical cross).
    /// </summary>
    public static GameObject BuildTacticalSplintModel(Material baseMat)
    {
        var root = new GameObject("Tactical_Splint_Model");
        root.transform.SetParent(GetContainer(), false);
        root.SetActive(true);

        var matOrange = CreateMat(baseMat, new Color(0.90f, 0.40f, 0.08f), 0.25f, 0.05f);
        var matSlate = CreateMat(baseMat, new Color(0.16f, 0.19f, 0.22f), 0.28f, 0.10f);
        var matStrap = CreateMat(baseMat, new Color(0.09f, 0.10f, 0.11f), 0.18f, 0.04f);
        var matMetal = CreateMat(baseMat, new Color(0.75f, 0.78f, 0.80f), 0.78f, 0.88f);
        var matWhite = CreateMat(baseMat, new Color(0.95f, 0.96f, 0.97f), 0.20f, 0.02f);

        // Curved rigid padded aluminum splint shell (3 angled trough segments)
        CreatePrim(PrimitiveType.Cube, root.transform, "Splint_Core",
            new Vector3(0f, 0f, 0f), Quaternion.identity,
            new Vector3(0.068f, 0.016f, 0.30f), matOrange);
        CreatePrim(PrimitiveType.Cube, root.transform, "Splint_Back",
            new Vector3(0f, -0.008f, 0f), Quaternion.identity,
            new Vector3(0.072f, 0.008f, 0.305f), matSlate);
        CreatePrim(PrimitiveType.Cube, root.transform, "Splint_WingL",
            new Vector3(-0.042f, 0.012f, 0f), Quaternion.Euler(0f, 0f, -32f),
            new Vector3(0.028f, 0.012f, 0.295f), matOrange);
        CreatePrim(PrimitiveType.Cube, root.transform, "Splint_WingR",
            new Vector3(0.042f, 0.012f, 0f), Quaternion.Euler(0f, 0f, 32f),
            new Vector3(0.028f, 0.012f, 0.295f), matOrange);

        // Dual Velcro fixation straps + metal buckles
        for (int i = -1; i <= 1; i += 2)
        {
            float z = i * 0.088f;
            CreatePrim(PrimitiveType.Cube, root.transform, $"Strap_{i}",
                new Vector3(0f, 0.002f, z), Quaternion.identity,
                new Vector3(0.102f, 0.032f, 0.028f), matStrap);
            CreatePrim(PrimitiveType.Cube, root.transform, $"Buckle_{i}",
                new Vector3(0f, 0.020f, z), Quaternion.identity,
                new Vector3(0.026f, 0.007f, 0.032f), matMetal);
        }

        // Crisp white medical cross badge in center
        CreatePrim(PrimitiveType.Cube, root.transform, "Cross_V",
            new Vector3(0f, 0.010f, 0f), Quaternion.identity,
            new Vector3(0.012f, 0.004f, 0.036f), matWhite);
        CreatePrim(PrimitiveType.Cube, root.transform, "Cross_H",
            new Vector3(0f, 0.010f, 0f), Quaternion.identity,
            new Vector3(0.036f, 0.004f, 0.012f), matWhite);

        var sockets = new GameObject("TacticalSplint_Sockets");
        sockets.transform.SetParent(root.transform, false);
        CreateSocket(sockets.transform, "Socket_HandGrip", new Vector3(0f, 0f, 0f));

        return root;
    }

    private static Texture2D CreateWoodTexture()
    {
        const int sz = 128;
        var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        var px = new Color[sz * sz];
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float wave = MathF.Sin((y * 0.35f) + MathF.Sin(x * 0.12f) * 2.2f) * 0.5f + 0.5f;
                float fine = MathF.Sin(y * 1.9f + x * 0.05f) * 0.08f;
                float v = Math.Clamp(wave * 0.7f + 0.3f + fine, 0f, 1f);
                px[y * sz + x] = new Color(0.24f + v * 0.22f, 0.12f + v * 0.12f, 0.06f + v * 0.06f, 1f);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    private static Texture2D CreateMetalTexture(float r, float g, float b)
    {
        const int sz = 64;
        var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        var px = new Color[sz * sz];
        var rng = new System.Random((int)((r + g + b) * 10000));
        for (int y = 0; y < sz; y++)
        {
            float streak = (float)(rng.NextDouble() * 0.045 - 0.022);
            for (int x = 0; x < sz; x++)
            {
                float grain = (float)(rng.NextDouble() * 0.025 - 0.012) + streak;
                px[y * sz + x] = new Color(Math.Clamp(r + grain, 0f, 1f), Math.Clamp(g + grain, 0f, 1f), Math.Clamp(b + grain, 0f, 1f), 1f);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    private static Texture2D CreateTankTexture()
    {
        const int sz = 128;
        var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        var px = new Color[sz * sz];
        var rng = new System.Random(4242);
        for (int y = 0; y < sz; y++)
        {
            // White industrial pressure stripe around upper-mid section of cylinder
            bool band = (y >= 82 && y <= 92);
            for (int x = 0; x < sz; x++)
            {
                float wear = (float)(rng.NextDouble() * 0.04 - 0.02);
                if (band)
                    px[y * sz + x] = new Color(0.82f + wear, 0.82f + wear, 0.76f + wear, 1f);
                else
                    px[y * sz + x] = new Color(0.24f + wear, 0.33f + wear, 0.22f + wear, 1f);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    private static void CreateSocket(Transform parent, string name, Vector3 localPos)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
    }

    private static GameObject CreatePrim(PrimitiveType type, Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) UnityEngine.Object.DestroyImmediate(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot;
        go.transform.localScale = scale;
        var rend = go.GetComponent<MeshRenderer>();
        if (rend != null && mat != null) rend.sharedMaterial = mat;
        return go;
    }

    private static Material CreateMat(Material baseMat, Color color, float smoothness, float metallic)
    {
        Material m = baseMat != null
            ? new Material(baseMat)
            : new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        m.color = color;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        UnityEngine.Object.DontDestroyOnLoad(m);
        return m;
    }

    private static Material CreateTexturedMat(Material baseMat, Texture2D tex, Color tint, float smoothness, float metallic)
    {
        var m = CreateMat(baseMat, tint, smoothness, metallic);
        m.mainTexture = tex;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        return m;
    }

    private static Vector3 Bezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
    }
}
