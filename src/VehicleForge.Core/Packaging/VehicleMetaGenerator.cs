using System.Text;
using VehicleForge.Core.Ir;
using VehicleForge.Core.Packaging;
using VehicleForge.Core.Reporting;

namespace VehicleForge.Core.Packaging;

/// <summary>
/// User-editable add-on identity + handling options (M8 flow). Every value has
/// a sensible default derived from the source; the UI always shows and lets
/// the user change them (no silent auto-generation).
/// </summary>
/// <param name="GameName">Display name shown in-game (vehicles.meta gameName).</param>
/// <param name="MakeName">Manufacturer (vehicles.meta vehicleMakeName, e.g. VAPID).</param>
/// <param name="VehicleClass">Category (vehicles.meta vehicleClass, e.g. VC_SPORT).</param>
/// <param name="HandlingMode">Stock (reuse the template vehicle's proven handling) or Sa (convert the SA handling.cfg entry).</param>
/// <param name="Layout">vehicles.meta layout (default from the profile).</param>
/// <param name="ModParts">M8 tuning: mod-shop parts the carcols modkit exposes (from ModPartsStep).</param>
/// <param name="Liveries">M8 paint-as-livery: livery texture names (from PaintAsLiveryStep).</param>
public sealed record AddonOptions(
    string? GameName = null,
    string? MakeName = null,
    string? VehicleClass = null,
    AddonHandlingMode HandlingMode = AddonHandlingMode.Stock,
    string? Layout = null,
    IReadOnlyList<Dictionary<string, object>>? ModParts = null,
    IReadOnlyList<string>? Liveries = null)
{
    /// <summary>Vehicle classes the game resolves for add-on cars (public schema names).</summary>
    public static readonly IReadOnlyList<string> VehicleClasses = new[]
    {
        "VC_COMPACT", "VC_SEDAN", "VC_SUV", "VC_COUPE", "VC_MUSCLE", "VC_SPORT_CLASSIC",
        "VC_SPORT", "VC_SUPER", "VC_MOTORCYCLE", "VC_OFF_ROAD", "VC_VAN", "VC_CYCLE",
        "VC_BOAT", "VC_UTILITY", "VC_SERVICE", "VC_EMERGENCY", "VC_MILITARY",
        "VC_COMMERCIAL", "VC_TRAIN", "VC_OPEN_WHEEL",
    };
}

/// <summary>Where an add-on's handling comes from.</summary>
public enum AddonHandlingMode
{
    /// <summary>Reuse the stock handling of the template vehicle (game-proven, D42).</summary>
    Stock,

    /// <summary>Convert the SA vehicle's own handling.cfg entry (performance carries over).</summary>
    Sa,
}

/// <summary>
/// Generates the meta set of an Enhanced vehicle add-on from authored
/// templates (data\templates\). Identity fields (display name, make, class,
/// layout, handling source) come from <see cref="AddonOptions"/> — user-set,
/// with derived defaults; nothing is silently auto-generated.
/// </summary>
public sealed class VehicleMetaGenerator
{
    /// <summary>Layout per profile name (milestone task 2; profile-driven).</summary>
    private static readonly Dictionary<string, string> ProfileLayouts =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["car-2door"] = "LAYOUT_STANDARD",
            // Game test (2026-12-02): LAYOUT_STANDARD_4DOOR leaves the vehicle
            // un-enterable in the Enhanced game (no entry prompt at all) — the
            // layout is not resolvable from our minimal vehiclelayouts.meta, and
            // the stock game data does not cover add-ons using it the way the
            // game resolves LAYOUT_STANDARD. All cars use LAYOUT_STANDARD until
            // a 4-door layout is authored and game-verified.
            ["car-4door"] = "LAYOUT_STANDARD",
        };

    /// <summary>Seat rows implied by the layout (animation/seat settings).</summary>
    private static readonly Dictionary<string, int> LayoutSeats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LAYOUT_STANDARD"] = 2,
        ["LAYOUT_STANDARD_4DOOR"] = 4,
    };

    private readonly string _templateDir;

    public VehicleMetaGenerator(string? templateDir = null)
    {
        _templateDir = templateDir ?? FindTemplatesDirectory();
    }

    /// <summary>The directory the templates were loaded from.</summary>
    public string TemplateDir => _templateDir;

    private static string FindTemplatesDirectory()
    {
        // data\templates lives at the repo root next to the solution; fall back
        // to a copy next to the exe (published layout) and to the repo root
        // resolved upward from the binary (tests).
        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "data", "templates"),
            Path.Combine(AppContext.BaseDirectory, "data", "templates"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "templates")),
        };
        return candidates.FirstOrDefault(Directory.Exists) ?? Path.Combine(Directory.GetCurrentDirectory(), "data", "templates");
    }

    /// <summary>
    /// Generates the full meta set for a converted SA vehicle:
    /// vehicles.meta, handling.meta (from the SA entry), carvariations.meta,
    /// carcols.meta, vehiclelayouts.meta, dlctext.meta, contentunlocks.meta,
    /// shop_vehicle.meta.
    /// </summary>
    /// <param name="saHandling">
    /// The SA handling entry (the user picked "convert the SA handling").
    /// When null, the vehicle keeps the stock handling of the template vehicle
    /// (the game-proven route: a stock handling id in vehicles.meta and an
    /// empty handling.meta) — see D42.
    /// </param>
    /// <param name="options">
    /// User-set identity values. Null fields fall back to derived defaults
    /// (capitalized model name for game/make; VC_UTILITY for class; the
    /// profile layout).
    /// </param>
    public Dictionary<string, string> Generate(
        Vehicle vehicle,
        string modelName,
        SaHandlingEntry? saHandling,
        string profile,
        Report report,
        string? stockHandlingId = null,
        string? stockMakeName = null,
        SaCarColours? saColours = null,
        AddonOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(vehicle);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var layout = options?.Layout
            ?? (ProfileLayouts.TryGetValue(profile, out var l) ? l : "LAYOUT_STANDARD");
        var seats = LayoutSeats.TryGetValue(layout, out var s) ? s : 2;

        result["vehicles.meta"] = GenerateVehiclesMeta(modelName, layout, seats, stockHandlingId, stockMakeName, report, options);
        result["handling.meta"] = GenerateHandlingMeta(modelName, saHandling, report, stockHandlingId);
        result["carvariations.meta"] = SubstituteModel(GenerateCarvariationsMeta(modelName, vehicle, report, saColours, options), modelName);
        result["carcols.meta"] = SubstituteModel(GenerateCarcolsMeta(modelName, vehicle, report, options), modelName);
        result["vehiclelayouts.meta"] = LoadTemplate("vehiclelayouts.meta");
        result["dlctext.meta"] = GenerateDlctextMeta(modelName, report);
        result["contentunlocks.meta"] = SubstituteModel(LoadTemplate("contentunlocks.meta"), modelName);
        result["shop_vehicle.meta"] = SubstituteModel(LoadTemplate("shop_vehicle.meta"), modelName);

        return result;
    }

    /// <summary>Substitutes the model placeholder in a templated meta.</summary>
    private static string SubstituteModel(string text, string modelName) =>
        text.Replace("{{MODEL}}", modelName);

    private string LoadTemplate(string name)
    {
        var path = Path.Combine(_templateDir, name);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Meta template '{name}' not found in '{_templateDir}'.", path);
        }

        return File.ReadAllText(path);
    }

    private string GenerateVehiclesMeta(
        string modelName, string layout, int seats, string? stockHandlingId, string? stockMakeName, Report report, AddonOptions? options)
    {
        var t = LoadTemplate("vehicles.meta");
        t = t.Replace("{{MODEL}}", modelName);
        t = t.Replace("{{LAYOUT}}", layout);

        // The handling id: the stock vehicle's handling when the template
        // provides one (game-proven route), otherwise the add-on's own entry.
        t = t.Replace("{{HANDLING_ID}}", string.IsNullOrWhiteSpace(stockHandlingId) ? modelName : stockHandlingId);

        // Identity: user-set values (M8 flow) with derived defaults — the
        // display name defaults to the capitalized model name, the make to the
        // stock make when reusing stock handling (its audio/camera profiles
        // match), else the model name. The UI always shows and can change them.
        var defaultGameName = char.ToUpperInvariant(modelName[0]) + modelName[1..];
        t = t.Replace("{{GAME_NAME}}", options?.GameName is { Length: > 0 } name ? name : defaultGameName);
        t = t.Replace("{{MAKE_NAME}}", options?.MakeName is { Length: > 0 } make ? make
            : string.IsNullOrWhiteSpace(stockMakeName) ? defaultGameName : stockMakeName);

        // Category: user-selected vehicleClass; the template default is
        // VC_UTILITY (kept when the UI sends nothing).
        if (options?.VehicleClass is { Length: > 0 } vehicleClass)
        {
            t = ReplaceTag(t, "vehicleClass", vehicleClass);
        }

        // The cover bound offsets: the stock vehicle's info when known.
        t = t.Replace("{{COVER_OFFSETS}}", string.IsNullOrWhiteSpace(stockHandlingId)
            ? string.Empty
            : $"{stockHandlingId}_COVER_OFFSET_INFO");

        // The audio hash: the stock vehicle's sound set when known (an empty
        // value leaves the vehicle mute), otherwise the model's own name.
        t = t.Replace("{{AUDIO_HASH}}", string.IsNullOrWhiteSpace(stockMakeName)
            ? modelName
            : stockMakeName);

        t = t.Replace("{{SEATS}}", seats.ToString(System.Globalization.CultureInfo.InvariantCulture));
        report.Info("VF-MET-100", $"Generated vehicles.meta for '{modelName}' (layout {layout}, {seats} seats).");
        return t;
    }

    /// <summary>Replaces a whole element's value in the templated XML.</summary>
    private static string ReplaceTag(string text, string tag, string value) =>
        System.Text.RegularExpressions.Regex.Replace(
            text,
            $@"(<{tag}>)\s*[^<]*?(</{tag}>)",
            $"${{1}}{value}${{2}}");

    private string GenerateCarvariationsMeta(string modelName, Vehicle vehicle, Report report, SaCarColours? saColours, AddonOptions? options)
    {
        var t = LoadTemplate("carvariations.meta");
        t = t.Replace("{{MODEL}}", modelName);

        // M7 task 7 (paint finishing): substitute the SA vehicle's colour
        // pairs into the first colour items. Each V colour item has 4 indices
        // (primary, secondary, pearl, wheel); SA pairs fill the first two,
        // the wheel keeps the proven 156 and the pearl the pair's secondary
        // (a mild pearlescent default) — conservative choices.
        if (saColours is { Pairs.Count: > 0 } colours)
        {
            var substituted = 0;
            var pattern = new System.Text.RegularExpressions.Regex(
                @"<indices content=""char_array"">\s*\r?\n\s*(\d+)\r?\n\s*(\d+)\r?\n\s*(\d+)\r?\n\s*(\d+)\r?\n\s*</indices>");
            var index = 0;
            t = pattern.Replace(t, match =>
            {
                if (index >= colours.Pairs.Count)
                {
                    return match.Value; // keep the template's proven colours
                }

                var (primary, secondary) = colours.Pairs[index++];
                substituted++;
                return match.Groups[1].Success
                    ? $"<indices content=\"char_array\">\n            {primary}\n            {secondary}\n            {secondary}\n            156\n          </indices>"
                    : match.Value;
            });

            report.Info("VF-MET-104",
                $"Paint finishing: {substituted} carvariations colour item(s) set from the SA carcols pairs.");
        }

        // M8 paint-as-livery: when the skin set replaces the default 6, the
        // carvariations livery flags must match its count (a true flag selects
        // that livery for the colour item).
        if (options?.Liveries is { Count: > 0 })
        {
            t = TrimVariationLiveries(t, options.Liveries.Count);
        }

        report.Info("VF-MET-101", $"Generated carvariations.meta for '{modelName}'.");
        return t;
    }

    /// <summary>Trims each colour item's livery flag list to the real livery count.</summary>
    private static string TrimVariationLiveries(string text, int liveryCount)
    {
        var pattern = new System.Text.RegularExpressions.Regex(
            @"<liveries>\s*(?:<Item value=""(?:true|false)""\s*/>\s*)+</liveries>",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        return pattern.Replace(text, match =>
        {
            var flags = string.Join("            ", Enumerable.Range(0, Math.Max(0, liveryCount))
                .Select(i => $"<Item value=\"{(i == 0 ? "true" : "false")}\" />{System.Environment.NewLine}          "));
            return $"<liveries>{System.Environment.NewLine}            {flags}</liveries>";
        });
    }

    private string GenerateCarcolsMeta(string modelName, Vehicle vehicle, Report report, AddonOptions? options)
    {
        var modParts = options?.ModParts;
        var liveries = options?.Liveries;
        var t = LoadTemplate("carcols.meta");
        t = t.Replace("{{MODEL}}", modelName);

        // M8 tuning: the modkit's visibleMods. Each mod part (harnessed SA upgrade
        // frame or synthesized) becomes one shop entry; the modelName matches the
        // drawable name the writer emitted, so the game toggles the right mesh.
        if (modParts is { Count: > 0 })
        {
            var sb = new StringBuilder();
            sb.AppendLine("      <visibleMods>");
            foreach (var mod in modParts)
            {
                var name = (string)mod["name"];
                var slot = (string)mod["slot"];
                sb.AppendLine("        <Item>");
                sb.AppendLine($"          <modelName>{name}</modelName>");
                sb.AppendLine($"          <modShopLabel>{name.ToUpperInvariant()}</modShopLabel>");
                sb.AppendLine("          <linkedModels />");
                sb.AppendLine("          <turnOffBones />");
                sb.AppendLine($"          <type>{ModSlotType(slot)}</type>");
                sb.AppendLine($"          <bone>{ModSlotBone(slot)}</bone>");
                sb.AppendLine("          <collisionBone>chassis</collisionBone>");
                sb.AppendLine("          <cameraPos>VMCP_DEFAULT</cameraPos>");
                sb.AppendLine("          <audioApply value=\"1.000000\" />");
                sb.AppendLine("          <weight value=\"0\" />");
                sb.AppendLine("          <turnOffExtra value=\"false\" />");
                sb.AppendLine("          <disableBonnetCamera value=\"false\" />");
                sb.AppendLine("          <allowBonnetSlide value=\"true\" />");
                sb.AppendLine("        </Item>");
            }

            sb.AppendLine("      </visibleMods>");
            t = ReplaceElement(t, "visibleMods", sb.ToString());
            report.Info("VF-MET-105", $"Modkit: {modParts.Count} visible mod entry(ies) written for '{modelName}'.");
        }

        // M8 paint-as-livery: the livery names the carvariations liveries list
        // references (the neutralized skin set, not the default 6).
        if (liveries is { Count: > 0 })
        {
            var sb = new StringBuilder();
            sb.AppendLine("      <liveryNames>");
            foreach (var livery in liveries)
            {
                sb.AppendLine($"        <Item>{livery}</Item>");
            }

            sb.AppendLine("      </liveryNames>");
            t = ReplaceElement(t, "liveryNames", sb.ToString());
            report.Info("VF-MET-106", $"Liveries: {liveries.Count} name(s) written for '{modelName}'.");
        }

        report.Info("VF-MET-102", $"Generated carcols.meta for '{modelName}'.");
        return t;
    }

    /// <summary>The carcols mod-slot type for an IR mod slot.</summary>
    private static string ModSlotType(string slot) => slot switch
    {
        "Spoiler" => "VMT_SPOILER",
        "BumperFront" => "VMT_BUMPER_F",
        "BumperRear" => "VMT_BUMPER_R",
        "Skirt" => "VMT_SKIRT",
        "Exhaust" => "VMT_EXHAUST",
        "Bonnet" => "VMT_BONNET",
        "Roof" => "VMT_ROOF",
        "Grille" => "VMT_GRILLE",
        "Intercooler" => "VMT_INTERCOOLER",
        _ => "VMT_SPOILER",
    };

    /// <summary>The bone the mod slot attaches to (matches the writer's attach bone).</summary>
    private static string ModSlotBone(string slot) => slot switch
    {
        "Spoiler" => "boot",
        "Bonnet" => "bonnet",
        "BumperFront" => "bumper_f",
        "BumperRear" => "bumper_r",
        _ => "chassis",
    };

    /// <summary>Replaces a whole element (self-closing or paired) with new content.</summary>
    private static string ReplaceElement(string text, string element, string replacement)
    {
        var pattern = $@"(<{element}\s*/>)|(<{element}>.*?</{element}>)";
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            pattern,
            replacement.TrimEnd(),
            System.Text.RegularExpressions.RegexOptions.Singleline);
    }

    private string GenerateDlctextMeta(string modelName, Report report)
    {
        var t = LoadTemplate("dlctext.meta");
        report.Info("VF-MET-103", $"Generated dlctext.meta for '{modelName}'.");
        return t;
    }

    /// <summary>Generates handling.meta from a parsed SA entry (conversion table in 03-format-reference).</summary>
    /// <param name="sa">
    /// The SA handling entry. When null, the vehicle keeps the stock handling
    /// of the template vehicle: vehicles.meta then names the stock handling id
    /// and handling.meta stays the empty container (the game-proven route, D42).
    /// </param>
    /// <param name="stockHandlingId">
    /// The stock vehicle whose handling the add-on reuses. When set and no SA
    /// entry exists, handling.meta is left empty.
    /// </param>
    private string GenerateHandlingMeta(string modelName, SaHandlingEntry? sa, Report report, string? stockHandlingId)
    {
        var t = LoadTemplate("handling.meta");

        if (sa is null)
        {
            if (!string.IsNullOrWhiteSpace(stockHandlingId))
            {
                // Game-proven route: the add-on reuses the stock handling entry,
                // so handling.meta carries no item of its own.
                t = t.Replace("{{ITEM}}", "    <!-- Add your car handling here -->");
                report.Info("VF-HND-301",
                    $"The add-on reuses the stock handling '{stockHandlingId}'; handling.meta is empty.");
                return t;
            }

            // No SA entry and no stock handling: emit a safe default item.
            t = t.Replace("{{ITEM}}", BuildDefaultHandlingItem(modelName));
            report.Warn("VF-HND-302",
                $"No SA handling entry for '{modelName}'; handling.meta uses template defaults. " +
                "Verify handling in-game.");
            return t;
        }
        static string V(decimal value) =>
            value.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture);

        // Conversion table (03-format-reference "SA -> V handling conversion"):
        // direct      : mass, centre of mass, traction bias, brake bias, steering lock, drag
        // converted   : velocity km/h -> fInitialDriveVelocityLimit (m/s), acceleration -> fInitialDriveForce,
        //               suspension force/damping stay SA-scaled (V uses comparable 0..2 range)
        // defaulted   : anything without a SA source (drive inertia default, engine type ignored,
        //               percent submerged -> 0.0 float fields kept at V defaults)
        var sb = new StringBuilder();
        sb.AppendLine("    <Item type=\"CHandlingDataMgr\">");
        sb.AppendLine($"      <handlingName>{modelName}</handlingName>");
        sb.AppendLine($"      <fMass value=\"{V(sa.Mass)}\" />");
        sb.AppendLine($"      <fInitialDragCoeff value=\"{V(sa.DragMult)}\" />");
        sb.AppendLine($"      <fPercentSubmerged value=\"{V(sa.PercentSubmerged)}\" />");
        sb.AppendLine("      <vecCentreOfMassOffset x=\"0.000000\" y=\"0.000000\" " +
            $"z=\"{V(sa.ComZ)}\" />");
        sb.AppendLine("      <vecCentreOfMassOverride x=\"0.000000\" y=\"0.000000\" z=\"0.000000\" />");
        sb.AppendLine("      <fDriveInertia value=\"1.000000\" />");
        sb.AppendLine($"      <nInitialDriveGears value=\"{sa.NumberOfGears}\" />");
        sb.AppendLine($"      <fInitialDriveForce value=\"{V(sa.EngineAcceleration / 10m)}\" />");
        sb.AppendLine($"      <fDriveMaxFlatVelocity value=\"{V(sa.MaxVelocityKmh / 3.6m)}\" />");
        sb.AppendLine($"      <fInitialEngineTorque value=\"{V(sa.EngineAcceleration / 10m)}\" />");
        sb.AppendLine($"      <fInitialTractionCurveMax value=\"{V(sa.TractionMultiplier * 1.4m)}\" />");
        sb.AppendLine("      <fInitialTractionCurveMin value=\"1.100000\" />");
        sb.AppendLine("      <fInitialTractionCurveLateral value=\"12.500000\" />");
        sb.AppendLine($"      <fLowSpeedTractionCurveMult value=\"{V(sa.TractionMultiplier)}\" />");
        sb.AppendLine($"      <fCamberStiffnesss value=\"0.000000\" />");
        sb.AppendLine("      <fDriveBiasFront value=\"" +
            V(sa.DriveType.Equals("F", StringComparison.OrdinalIgnoreCase) ? 0.8m :
              sa.DriveType.Equals("R", StringComparison.OrdinalIgnoreCase) ? 0.2m : 0.5m) + "\" />");
        sb.AppendLine($"      <nNumGears value=\"{sa.NumberOfGears}\" />");
        sb.AppendLine($"      <fSteeringLock value=\"{V(sa.SteeringLock)}\" />");
        sb.AppendLine($"      <fBrakeForce value=\"{V(sa.BrakeDeceleration / 2m)}\" />");
        sb.AppendLine($"      <fBrakeBiasFront value=\"{V(sa.BrakeBias)}\" />");
        sb.AppendLine($"      <fHandBrakeForce value=\"{V(sa.BrakeDeceleration / 2m)}\" />");
        sb.AppendLine("      <fHandBrakeBiasFront value=\"0.600000\" />");
        sb.AppendLine("      <fTractionCurveLength value=\"0.150000\" />");
        sb.AppendLine($"      <fLowSpeedTractionCurveMult2 value=\"{V(sa.TractionMultiplier)}\" />");
        sb.AppendLine($"      <fTractionBiasFront value=\"{V(sa.TractionBias)}\" />");
        sb.AppendLine($"      <fCamberStiffness value=\"0.000000\" />");
        sb.AppendLine($"      <fToeFront value=\"0.000000\" />");
        sb.AppendLine($"      <fToeRear value=\"0.000000\" />");
        sb.AppendLine("      <fSuspensionForce value=\"" + V(sa.SuspensionForceLevel / 10m) + "\" />");
        sb.AppendLine("      <fSuspensionCompDamp value=\"" + V(sa.SuspensionDamping) + "\" />");
        sb.AppendLine("      <fSuspensionReboundDamp value=\"" + V(sa.SuspensionDamping * 2m) + "\" />");
        sb.AppendLine($"      <fSuspensionHeight value=\"0.000000\" />");
        sb.AppendLine($"      <fSuspensionUpperLimit value=\"{V(sa.SuspensionUpperLimit)}\" />");
        sb.AppendLine($"      <fSuspensionLowerLimit value=\"{V(sa.SuspensionLowerLimit)}\" />");
        sb.AppendLine($"      <fSuspensionRaise value=\"0.000000\" />");
        sb.AppendLine("      <fSuspensionSmallerContactScales x=\"0.000000\" y=\"0.000000\" z=\"0.000000\" />");
        sb.AppendLine($"      <fAntiRollBarForce value=\"0.800000\" />");
        sb.AppendLine("      <fAntiRollBarBiasFront value=\"0.600000\" />");
        sb.AppendLine("      <fRollStabilityFront value=\"0.100000\" />");
        sb.AppendLine("      <fRollStabilityRear value=\"0.100000\" />");
        sb.AppendLine($"      <fImpactDamageMult value=\"{V(sa.CollisionDamageMult)}\" />");
        sb.AppendLine("      <fWeaponDamageMult value=\"0.500000\" />");
        sb.AppendLine($"      <fDeformationDamageMult value=\"{V(sa.CollisionDamageMult)}\" />");
        sb.AppendLine("      <fEngineDamageMult value=\"1.500000\" />");
        sb.AppendLine("      <fPetrolTankVolume value=\"65.000000\" />");
        sb.AppendLine("      <fPetrolConsumptionRate value=\"25.000000\" />");
        sb.AppendLine("      <fSeatOffsetDistance value=\"" + V(sa.SeatOffset) + "\" />");
        sb.AppendLine("      <fMoneyValue value=\"" + V(sa.MonetaryValue) + "\" />");
        sb.AppendLine("      <fMonetaryValue value=\"" + V(sa.MonetaryValue) + "\" />");
        sb.AppendLine("      <strHandlingFlags>04000000</strHandlingFlags>");
        sb.AppendLine("      <strDamageFlags>0</strDamageFlags>");
        sb.AppendLine($"      <AIHandling>average</AIHandling>");
        sb.AppendLine("      <fInitialDriveEfficiency value=\"0.850000\" />");
        sb.AppendLine("      <fInitialDriveMaxFlatVel value=\"" + V(sa.MaxVelocityKmh / 3.6m) + "\" />");
        sb.AppendLine("      <fDriveMaxFlatVelocity2 value=\"" + V(sa.MaxVelocityKmh / 3.6m) + "\" />");
        sb.AppendLine("      <fBreakableTension value=\"2.000000\" />");
        sb.AppendLine("      <fSkidmarksFactor value=\"0.500000\" />");
        sb.AppendLine("      <fSuspensionWidth value=\"0.600000\" />");
        sb.AppendLine("    </Item>");

        t = t.Replace("{{ITEM}}", sb.ToString());
        report.Info("VF-HND-100",
            $"Converted SA handling for '{sa.Name}' into handling.meta " +
            "(direct: mass/drag/CoM/traction/brake/steer; " +
            "converted: velocity km/h->m/s, accel->drive force; defaulted: engine damage, fuel).");
        return t;
    }

    /// <summary>The default handling item when no SA entry exists (V-safe values).</summary>
    private static string BuildDefaultHandlingItem(string modelName) =>
        $$"""
            <Item type="CHandlingDataMgr">
              <handlingName>{{modelName}}</handlingName>
              <fMass value="1400.000000" />
              <fInitialDragCoeff value="2.000000" />
              <fPercentSubmerged value="70.000000" />
              <vecCentreOfMassOffset x="0.000000" y="0.000000" z="-0.200000" />
              <vecCentreOfMassOverride x="0.000000" y="0.000000" z="0.000000" />
              <fDriveInertia value="1.000000" />
              <nInitialDriveGears value="5" />
              <fInitialDriveForce value="0.200000" />
              <fDriveMaxFlatVelocity value="55.000000" />
              <fInitialEngineTorque value="0.200000" />
              <nNumGears value="5" />
              <fSteeringLock value="34.000000" />
              <fBrakeForce value="4.000000" />
              <fBrakeBiasFront value="0.520000" />
              <fHandBrakeForce value="4.000000" />
              <fHandBrakeBiasFront value="0.600000" />
              <fTractionCurveMax value="1.100000" />
              <fTractionCurveMin value="1.100000" />
              <fTractionCurveLateral value="12.500000" />
              <fLowSpeedTractionCurveMult value="0.750000" />
              <fCamberStiffness value="0.000000" />
              <fToeFront value="0.000000" />
              <fToeRear value="0.000000" />
              <fDriveBiasFront value="0.500000" />
              <fSuspensionForce value="2.000000" />
              <fSuspensionCompDamp value="1.000000" />
              <fSuspensionReboundDamp value="2.000000" />
              <fSuspensionHeight value="0.000000" />
              <fSuspensionUpperLimit value="0.300000" />
              <fSuspensionLowerLimit value="-0.150000" />
              <fSuspensionRaise value="0.000000" />
              <fAntiRollBarForce value="0.800000" />
              <fAntiRollBarBiasFront value="0.600000" />
              <fRollStabilityFront value="0.100000" />
              <fRollStabilityRear value="0.100000" />
              <fImpactDamageMult value="1.500000" />
              <fWeaponDamageMult value="0.500000" />
              <fDeformationDamageMult value="0.800000" />
              <fEngineDamageMult value="1.500000" />
              <fPetrolTankVolume value="65.000000" />
              <fPetrolConsumptionRate value="25.000000" />
              <fSeatOffsetDistance value="0.150000" />
              <fMoneyValue value="35000.000000" />
              <fMonetaryValue value="35000.000000" />
              <strHandlingFlags>04000000</strHandlingFlags>
              <strDamageFlags>0</strDamageFlags>
              <AIHandling>average</AIHandling>
              <fInitialDriveEfficiency value="0.850000" />
              <fInitialDriveMaxFlatVel value="55.000000" />
              <fBreakableTension value="2.000000" />
              <fSkidmarksFactor value="0.500000" />
              <fSuspensionWidth value="0.600000" />
            </Item>
        """;
}
