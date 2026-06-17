using SuppaBattle.Core;

namespace SuppaBattle.Presentation;

public sealed record PresentationDefinition(
    IReadOnlyList<AnimationDefinition> Animations,
    IReadOnlyList<AssetDefinition> Assets,
    IReadOnlyList<VisualAttachmentDefinition> VisualAttachments,
    string? BattleThemeAssetId = null,
    string? BattleBackgroundAssetId = null,
    IReadOnlyList<AffinityStyleDefinition>? AffinityStyles = null,
    TechniqueResourceStyleDefinition? TechniqueResourceStyle = null,
    BattleTextDefinition? BattleText = null,
    IReadOnlyList<AudioCategoryDefinition>? AudioCategories = null,
    IReadOnlyList<AssetRootDefinition>? AssetRoots = null)
{
    public string? MainMenuThemeAssetId { get; init; }

    public IReadOnlyList<AffinityStyleDefinition> AffinityStyles { get; init; } = AffinityStyles?.ToArray() ?? [];

    public TechniqueResourceStyleDefinition? TechniqueResourceStyle { get; init; } = TechniqueResourceStyle;

    public BattleTextDefinition? BattleText { get; init; } = BattleText;

    public IReadOnlyList<AudioCategoryDefinition> AudioCategories { get; init; } = AudioCategories?.ToArray() ?? [];

    public IReadOnlyList<AssetRootDefinition> AssetRoots { get; init; } = AssetRoots?.ToArray() ?? [];

    public AnimationDefinition GetAnimation(string id)
    {
        return Animations.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))
               ?? throw new ContentValidationException($"Animation '{id}' is not defined.");
    }

    public void Validate()
    {
        var assetIds = Assets.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var animationIds = Animations.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var audioCategoryIds = AudioCategories.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assetRootIds = AssetRoots.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var animation in Animations)
        {
            foreach (var spriteKey in animation.Root.ReferencedAssetIds())
            {
                if (!assetIds.Contains(spriteKey))
                {
                    throw new ContentValidationException($"Animation '{animation.Id}' references missing asset '{spriteKey}'.");
                }
            }
        }

        foreach (var attachment in VisualAttachments)
        {
            foreach (var assetId in attachment.ReferencedAssetIds())
            {
                if (!assetIds.Contains(assetId))
                {
                    throw new ContentValidationException($"Visual attachment '{attachment.Id}' references missing asset '{assetId}'.");
                }
            }

            foreach (var animationId in attachment.ReferencedAnimationIds())
            {
                if (!animationIds.Contains(animationId))
                {
                    throw new ContentValidationException($"Visual attachment '{attachment.Id}' references missing animation '{animationId}'.");
                }
            }
        }

        foreach (var asset in Assets)
        {
            if (!string.IsNullOrWhiteSpace(asset.AudioCategoryId) && !audioCategoryIds.Contains(asset.AudioCategoryId))
            {
                throw new ContentValidationException($"Asset '{asset.Id}' references missing audio category '{asset.AudioCategoryId}'.");
            }

            if (!string.IsNullOrWhiteSpace(asset.AssetRootId) && !assetRootIds.Contains(asset.AssetRootId))
            {
                throw new ContentValidationException($"Asset '{asset.Id}' references missing asset root '{asset.AssetRootId}'.");
            }
        }

        if (!string.IsNullOrWhiteSpace(MainMenuThemeAssetId) && !assetIds.Contains(MainMenuThemeAssetId))
        {
            throw new ContentValidationException($"Main menu theme references missing asset '{MainMenuThemeAssetId}'.");
        }

        if (!string.IsNullOrWhiteSpace(BattleThemeAssetId) && !assetIds.Contains(BattleThemeAssetId))
        {
            throw new ContentValidationException($"Battle theme references missing asset '{BattleThemeAssetId}'.");
        }

        if (!string.IsNullOrWhiteSpace(BattleBackgroundAssetId) && !assetIds.Contains(BattleBackgroundAssetId))
        {
            throw new ContentValidationException($"Battle background references missing asset '{BattleBackgroundAssetId}'.");
        }
    }
}

public sealed record AnimationDefinition(string Id, AnimationStep Root);

public sealed record AssetDefinition(
    string Id,
    string Path,
    string Kind,
    string? AudioCategoryId = null,
    string? AssetRootId = null);

public sealed record AssetRootDefinition(string Id, string Path);

public enum AudioCategoryRole
{
    SoundEffect,
    Music,
    Ambient,
    Ui,
    Voice,
}

public sealed record AudioCategoryDefinition(
    string Id,
    AudioCategoryRole Role = AudioCategoryRole.SoundEffect,
    decimal Volume = 1m,
    decimal? DuckMusicTo = null,
    int DuckReleaseMs = 0);

public sealed record AffinityStyleDefinition(
    string AffinityId,
    string AccentColor,
    string? ForegroundColor = null);

public sealed record BattleTextDefinition(
    IReadOnlyDictionary<string, BattleTokenTextDefinition>? Tokens = null,
    IReadOnlyDictionary<string, BattleTraitTextDefinition>? Traits = null,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Failures = null)
{
    public IReadOnlyDictionary<string, BattleTokenTextDefinition> Tokens { get; init; } =
        ToMap(Tokens);

    public IReadOnlyDictionary<string, BattleTraitTextDefinition> Traits { get; init; } =
        ToMap(Traits);

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Failures { get; init; } =
        ToNestedMap(Failures);

    private static IReadOnlyDictionary<string, T> ToMap<T>(IReadOnlyDictionary<string, T>? values)
    {
        return values is null
            ? new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, T>(values, StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ToNestedMap(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? values)
    {
        return values is null
            ? new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            : values.ToDictionary(
                x => x.Key,
                x => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(x.Value, StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);
    }
}

public sealed record BattleTokenTextDefinition(
    IReadOnlyDictionary<string, string>? Applied = null,
    IReadOnlyDictionary<string, string>? Cleared = null,
    IReadOnlyDictionary<string, string>? Blocked = null)
{
    public IReadOnlyDictionary<string, string> Applied { get; init; } = ToLocalizedMap(Applied);

    public IReadOnlyDictionary<string, string> Cleared { get; init; } = ToLocalizedMap(Cleared);

    public IReadOnlyDictionary<string, string> Blocked { get; init; } = ToLocalizedMap(Blocked);

    private static IReadOnlyDictionary<string, string> ToLocalizedMap(IReadOnlyDictionary<string, string>? values)
    {
        return values is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
    }
}

public sealed record BattleTraitTextDefinition(IReadOnlyDictionary<string, string>? Activated = null)
{
    public IReadOnlyDictionary<string, string> Activated { get; init; } = ToLocalizedMap(Activated);

    private static IReadOnlyDictionary<string, string> ToLocalizedMap(IReadOnlyDictionary<string, string>? values)
    {
        return values is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
    }
}

public sealed record TechniqueResourceStyleDefinition(
    IReadOnlyDictionary<string, string>? ShortNames = null,
    IReadOnlyDictionary<string, string>? DisplayNames = null)
{
    public IReadOnlyDictionary<string, string> ShortNames { get; init; } =
        ToLocalizedMap(ShortNames);

    public IReadOnlyDictionary<string, string> DisplayNames { get; init; } =
        ToLocalizedMap(DisplayNames);

    public string GetShortName(string? locale)
    {
        return Resolve(ShortNames, locale, "Uses");
    }

    public string GetDisplayName(string? locale)
    {
        return Resolve(DisplayNames, locale, GetShortName(locale));
    }

    private static IReadOnlyDictionary<string, string> ToLocalizedMap(IReadOnlyDictionary<string, string>? values)
    {
        return values is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
    }

    private static string Resolve(IReadOnlyDictionary<string, string> values, string? locale, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(locale))
        {
            if (values.TryGetValue(locale, out var exact) && !string.IsNullOrWhiteSpace(exact))
            {
                return exact;
            }

            var neutral = locale.Split('-', '_')[0];
            if (values.TryGetValue(neutral, out var neutralValue) && !string.IsNullOrWhiteSpace(neutralValue))
            {
                return neutralValue;
            }
        }

        if (values.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english))
        {
            return english;
        }

        return values.Values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? fallback;
    }
}

public sealed record VisualAttachmentDefinition(
    string Id,
    string TokenId,
    VisualAttachmentScope Scope,
    ActorAnchor Target,
    string Layer,
    bool Loop,
    VisualAttachmentVisualDefinition Visual)
{
    public string? AssetId => Visual.AssetId;

    public string? AnimationId => Visual.AnimationId;

    public SpriteClusterVisualDefinition? SpriteCluster => Visual.SpriteCluster;

    public VisualAttachmentKind Kind => Visual.Kind;

    public string Color => Visual.Color;

    public decimal Opacity => Visual.Opacity;

    public IEnumerable<string> ReferencedAssetIds()
    {
        return Visual.ReferencedAssetIds();
    }

    public IEnumerable<string> ReferencedAnimationIds()
    {
        return Visual.ReferencedAnimationIds();
    }

    public IEnumerable<string> ReferencedTokenIds()
    {
        yield return TokenId;
    }
}

public sealed record VisualAttachmentVisualDefinition(
    VisualAttachmentKind Kind,
    string? AssetId = null,
    string? AnimationId = null,
    string Color = "#FFDD44",
    decimal Opacity = 0.58m,
    SpriteClusterVisualDefinition? SpriteCluster = null)
{
    public IEnumerable<string> ReferencedAssetIds()
    {
        if (SpriteCluster is not null && !string.IsNullOrWhiteSpace(AssetId))
        {
            yield return AssetId;
            yield break;
        }

        if (!string.IsNullOrWhiteSpace(AssetId))
        {
            yield return AssetId;
        }
    }

    public IEnumerable<string> ReferencedAnimationIds()
    {
        if (!string.IsNullOrWhiteSpace(AnimationId))
        {
            yield return AnimationId;
        }
    }
}

public enum VisualAttachmentScope
{
    Combatant,
    Side,
    Field,
}

public enum VisualAttachmentKind
{
    Asset,
    Shield,
    Animation,
    SpriteCluster,
}

public sealed record SpriteClusterVisualDefinition(
    decimal SizePixels,
    decimal Opacity,
    decimal BobPixels,
    int BobDurationMs,
    IReadOnlyList<SpriteClusterSpriteDefinition> Sprites);

public sealed record SpriteClusterSpriteDefinition(
    decimal OffsetX,
    decimal OffsetY,
    decimal Scale = 1m,
    decimal Phase = 0m);

public abstract record AnimationStep
{
    public virtual IEnumerable<string> ReferencedAssetIds()
    {
        yield break;
    }

    public virtual IEnumerable<SyncBattleEventStep> BattleEventSyncs()
    {
        yield break;
    }

    public virtual IEnumerable<string> ReferencedTokenIds()
    {
        yield break;
    }
}

public sealed record SequenceStep(IReadOnlyList<AnimationStep> Steps) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds() => Steps.SelectMany(x => x.ReferencedAssetIds());

    public override IEnumerable<SyncBattleEventStep> BattleEventSyncs() => Steps.SelectMany(x => x.BattleEventSyncs());

    public override IEnumerable<string> ReferencedTokenIds() => Steps.SelectMany(x => x.ReferencedTokenIds());
}

public sealed record ParallelStep(IReadOnlyList<AnimationStep> Steps) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds() => Steps.SelectMany(x => x.ReferencedAssetIds());

    public override IEnumerable<SyncBattleEventStep> BattleEventSyncs() => Steps.SelectMany(x => x.BattleEventSyncs());

    public override IEnumerable<string> ReferencedTokenIds() => Steps.SelectMany(x => x.ReferencedTokenIds());
}

public sealed record RepeatStep(AnimationStep Step, int Count) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds() => Step.ReferencedAssetIds();

    public override IEnumerable<SyncBattleEventStep> BattleEventSyncs() => Step.BattleEventSyncs();

    public override IEnumerable<string> ReferencedTokenIds() => Step.ReferencedTokenIds();
}

public sealed record FeatureGateStep(
    PresentationFeature Feature,
    AnimationStep Step,
    AnimationStep? Fallback) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        foreach (var assetId in Step.ReferencedAssetIds())
        {
            yield return assetId;
        }

        if (Fallback is not null)
        {
            foreach (var assetId in Fallback.ReferencedAssetIds())
            {
                yield return assetId;
            }
        }
    }

    public override IEnumerable<SyncBattleEventStep> BattleEventSyncs()
    {
        foreach (var sync in Step.BattleEventSyncs())
        {
            yield return sync;
        }

        if (Fallback is not null)
        {
            foreach (var sync in Fallback.BattleEventSyncs())
            {
                yield return sync;
            }
        }
    }

    public override IEnumerable<string> ReferencedTokenIds()
    {
        foreach (var tokenId in Step.ReferencedTokenIds())
        {
            yield return tokenId;
        }

        if (Fallback is not null)
        {
            foreach (var tokenId in Fallback.ReferencedTokenIds())
            {
                yield return tokenId;
            }
        }
    }
}

public enum PresentationFeature
{
    Audio,
    Music,
    AnimatedSprites,
    Particles,
    CameraTransforms,
    ExpensiveEffects,
    GpuEffects,
}

public sealed record WaitStep(int DurationMs) : AnimationStep;

public sealed record PlaySoundStep(string SoundId, decimal Pitch = 1m, decimal Volume = 1m, int DelayMs = 0) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SoundId;
    }
}

public sealed record PlayActorSoundStep(
    ActorAnchor Actor,
    string SoundId,
    decimal Pitch,
    decimal Volume = 1m,
    int DelayMs = 0) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        if (!SoundId.Contains('{', StringComparison.Ordinal)
            && !SoundId.Contains('}', StringComparison.Ordinal))
        {
            yield return SoundId;
        }
    }
}

public sealed record LungeActorStep(
    ActorAnchor Actor,
    decimal Distance,
    int DurationMs,
    AnimationEasing Easing) : AnimationStep;

public sealed record ShiftActorStep(
    ActorAnchor Actor,
    decimal ForwardOffset,
    decimal VerticalOffset,
    int DurationMs,
    AnimationEasing Easing) : AnimationStep;

public sealed record ReturnActorStep(
    ActorAnchor Actor,
    int DurationMs,
    AnimationEasing Easing) : AnimationStep;

public sealed record FadeActorStep(
    ActorAnchor Actor,
    decimal Opacity,
    int DurationMs,
    AnimationEasing Easing) : AnimationStep;

public sealed record ScaleActorStep(
    ActorAnchor Actor,
    decimal Scale,
    int DurationMs,
    AnimationEasing Easing,
    decimal? ScaleX = null,
    decimal? ScaleY = null) : AnimationStep;

public sealed record RotateActorStep(
    ActorAnchor Actor,
    decimal Degrees,
    int DurationMs,
    AnimationEasing Easing) : AnimationStep;

public sealed record BlinkActorStep(
    ActorAnchor Actor,
    int Blinks,
    int DurationMs,
    decimal MinimumOpacity) : AnimationStep;

public sealed record ResetActorVisualStep(ActorAnchor Actor) : AnimationStep;

public sealed record SetActorVisibilityStep(
    ActorAnchor Actor,
    bool IsVisible,
    decimal? Opacity = null) : AnimationStep;

public sealed record SetActorAnimationPausedStep(
    ActorAnchor Actor,
    bool IsPaused) : AnimationStep;

public sealed record PrepareEntryPoseStep(
    ActorAnchor Actor,
    decimal BackOffset,
    decimal VerticalOffset,
    decimal Scale,
    decimal Opacity) : AnimationStep;

public sealed record ShakeActorStep(
    ActorAnchor Target,
    decimal Amplitude,
    int Oscillations,
    int DurationMs) : AnimationStep;

public sealed record TintActorStep(
    ActorAnchor Target,
    string Color,
    decimal Opacity,
    int DurationMs,
    int FadeInMs,
    int FadeOutMs) : AnimationStep;

public sealed record BurrowActorStep(
    ActorAnchor Actor,
    string SurfaceAssetId,
    decimal SurfaceSizePixels,
    int DurationMs,
    AnimationEasing Easing,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SurfaceAssetId;
    }
}

public sealed record EmergeActorStep(
    ActorAnchor Actor,
    string SurfaceAssetId,
    decimal SurfaceSizePixels,
    int DurationMs,
    AnimationEasing Easing,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SurfaceAssetId;
    }
}

public sealed record SpawnProjectileStep(
    string SpriteKey,
    ActorAnchor Origin,
    ActorAnchor Destination,
    int DurationMs,
    decimal SizePixels = 42m) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;
    }
}

public sealed record ProjectileBarrageStep(
    string? ParticleAssetId,
    ActorAnchor Origin,
    ActorAnchor Destination,
    int Count,
    decimal SizePixels,
    decimal Spread,
    int StaggerDelayMs,
    int TravelDurationMs,
    AnimationEasing Easing,
    string Color,
    string Layer,
    string? ParticleShaderAssetId = null,
    IReadOnlyDictionary<string, ShaderUniformValue>? ParticleShaderUniforms = null,
    decimal ParticleHeightRatio = 1m) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        if (!string.IsNullOrWhiteSpace(ParticleAssetId))
        {
            yield return ParticleAssetId;
        }

        if (!string.IsNullOrWhiteSpace(ParticleShaderAssetId))
        {
            yield return ParticleShaderAssetId;
        }
    }
}

public sealed record ArcProjectileStep(
    string SpriteKey,
    ActorAnchor Origin,
    ActorAnchor Destination,
    decimal SizePixels,
    decimal ArcHeight,
    int DurationMs,
    bool RotateAlongTrajectory,
    decimal RotationOffsetDegrees,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;
    }
}

public sealed record ArcProjectileBarrageStep(
    string SpriteKey,
    ActorAnchor Origin,
    ActorAnchor Destination,
    int Count,
    decimal SizePixels,
    decimal ArcHeight,
    decimal Spread,
    int LaunchWindowMs,
    int TravelDurationMs,
    AnimationEasing Easing,
    bool RotateAlongTrajectory,
    decimal RotationOffsetDegrees,
    decimal RotationJitterDegrees,
    decimal Seed,
    string Layer,
    string? ParticleShaderAssetId = null,
    IReadOnlyDictionary<string, ShaderUniformValue>? ParticleShaderUniforms = null,
    decimal ParticleHeightRatio = 1m) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;

        if (!string.IsNullOrWhiteSpace(ParticleShaderAssetId))
        {
            yield return ParticleShaderAssetId;
        }
    }
}

public sealed record ProjectileFlockStep(
    string SpriteKey,
    ActorAnchor Origin,
    ActorAnchor Destination,
    int Count,
    decimal SizePixels,
    decimal Spread,
    int LaunchWindowMs,
    int TravelDurationMs,
    AnimationEasing Easing,
    bool RotateAlongTrajectory,
    decimal RotationOffsetDegrees,
    decimal RotationJitterDegrees,
    decimal Seed,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;
    }
}

public sealed record ShowSpriteFrameStep(
    string SpriteKey,
    ActorAnchor Target,
    int FrameIndex,
    int DurationMs) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;
    }
}

public sealed record PlaySpriteAnimationStep(
    string SpriteKey,
    ActorAnchor Target,
    int StartFrame,
    int FrameCount,
    int FrameDurationMs,
    bool Loop,
    string Layer = "effect") : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;
    }
}

public sealed record ConvergeSpritePairStep(
    string FirstSpriteKey,
    string SecondSpriteKey,
    ActorAnchor Target,
    SpritePairAxis Axis,
    decimal SizePixels,
    decimal OpenOffsetPixels,
    decimal ClosedOffsetPixels,
    int DurationMs,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return FirstSpriteKey;
        yield return SecondSpriteKey;
    }
}

public sealed record SyncBattleEventStep(
    BattleEventKind EventKind,
    string? SourceId,
    string? DetailId,
    int Occurrence,
    int PauseMs) : AnimationStep
{
    public override IEnumerable<SyncBattleEventStep> BattleEventSyncs()
    {
        yield return this;
    }
}

public sealed record CalculationSwitchStep(
    string ModifierLabel,
    IReadOnlyList<CalculationSwitchBranch> Branches,
    AnimationStep? Default) : AnimationStep
{
    public AnimationStep? SelectStep(
        IReadOnlyList<CalculationTrace> calculations,
        string? subjectId,
        string? targetId,
        string? sourceId)
    {
        ArgumentNullException.ThrowIfNull(calculations);

        var modifier = calculations
            .Where(calculation => MatchesCalculation(calculation, subjectId, targetId, sourceId))
            .SelectMany(calculation => calculation.Modifiers)
            .FirstOrDefault(modifier => string.Equals(modifier.Label, ModifierLabel, StringComparison.OrdinalIgnoreCase));

        if (modifier is null)
        {
            return Default;
        }

        var value = modifier.Operand ?? modifier.ResultValue;
        return Branches.FirstOrDefault(branch => branch.Matches(value))?.Step ?? Default;
    }

    public override IEnumerable<string> ReferencedAssetIds()
    {
        foreach (var assetId in Branches.SelectMany(branch => branch.Step.ReferencedAssetIds()))
        {
            yield return assetId;
        }

        if (Default is not null)
        {
            foreach (var assetId in Default.ReferencedAssetIds())
            {
                yield return assetId;
            }
        }
    }

    public override IEnumerable<SyncBattleEventStep> BattleEventSyncs()
    {
        foreach (var sync in Branches.SelectMany(branch => branch.Step.BattleEventSyncs()))
        {
            yield return sync;
        }

        if (Default is not null)
        {
            foreach (var sync in Default.BattleEventSyncs())
            {
                yield return sync;
            }
        }
    }

    public override IEnumerable<string> ReferencedTokenIds()
    {
        foreach (var tokenId in Branches.SelectMany(branch => branch.Step.ReferencedTokenIds()))
        {
            yield return tokenId;
        }

        if (Default is not null)
        {
            foreach (var tokenId in Default.ReferencedTokenIds())
            {
                yield return tokenId;
            }
        }
    }

    private static bool MatchesCalculation(
        CalculationTrace calculation,
        string? subjectId,
        string? targetId,
        string? sourceId)
    {
        return calculation.Kind == CalculationKind.Damage
               && MatchesId(calculation.SubjectId, subjectId)
               && MatchesId(calculation.TargetId, targetId)
               && MatchesId(calculation.SourceId, sourceId);
    }

    private static bool MatchesId(string? calculationValue, string? cueValue)
    {
        return string.IsNullOrWhiteSpace(cueValue)
               || string.Equals(calculationValue, cueValue, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record CalculationSwitchBranch(
    CalculationComparison Comparison,
    decimal Value,
    AnimationStep Step)
{
    public bool Matches(decimal value)
    {
        return Comparison switch
        {
            CalculationComparison.LessThan => value < Value,
            CalculationComparison.LessThanOrEqual => value <= Value,
            CalculationComparison.Equal => value == Value,
            CalculationComparison.GreaterThanOrEqual => value >= Value,
            CalculationComparison.GreaterThan => value > Value,
            _ => false,
        };
    }
}

public enum CalculationComparison
{
    LessThan,
    LessThanOrEqual,
    Equal,
    GreaterThanOrEqual,
    GreaterThan,
}

public sealed record ShakeCameraStep(
    ActorAnchor Target,
    decimal Magnitude,
    int DurationMs) : AnimationStep;

public sealed record ZoomCameraStep(
    ActorAnchor Target,
    decimal Scale,
    int DurationMs) : AnimationStep;

public sealed record ShowTokenOverlayStep(
    string TokenId,
    string OverlayAssetId,
    ActorAnchor Target,
    string Layer,
    int DurationMs,
    bool Loop) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return OverlayAssetId;
    }

    public override IEnumerable<string> ReferencedTokenIds()
    {
        yield return TokenId;
    }
}

public sealed record EmitParticlesStep(
    string ParticleAssetId,
    ActorAnchor Origin,
    int Count,
    decimal SpreadRadius,
    int DurationMs,
    int ParticleLifetimeMs,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return ParticleAssetId;
    }
}

public sealed record SparkleBurstStep(
    ActorAnchor Target,
    int Count,
    decimal SizePixels,
    decimal SpreadRadius,
    int DurationMs,
    int StaggerDelayMs,
    string Color,
    string Layer) : AnimationStep;

public sealed record RisingParticlesStep(
    string? ParticleAssetId,
    ActorAnchor Target,
    int Count,
    decimal SizePixels,
    decimal SpreadX,
    decimal RiseDistance,
    int DurationMs,
    int StaggerDelayMs,
    string Color,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        if (!string.IsNullOrWhiteSpace(ParticleAssetId))
        {
            yield return ParticleAssetId;
        }
    }
}

public sealed record FallingSpritesStep(
    string SpriteKey,
    ActorAnchor Target,
    int Count,
    decimal SizePixels,
    decimal SpreadX,
    decimal FallDistance,
    int DurationMs,
    int StaggerDelayMs,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;
    }
}

public sealed record OrbitSpritesStep(
    string SpriteKey,
    ActorAnchor Target,
    int Count,
    decimal SizePixels,
    decimal RadiusX,
    decimal RadiusY,
    decimal Orbits,
    int DurationMs,
    string Layer) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return SpriteKey;
    }
}

public sealed record BeamStep(
    ActorAnchor Origin,
    ActorAnchor Destination,
    string Color,
    decimal WidthPixels,
    int DurationMs,
    string Layer) : AnimationStep;

public sealed record TrailStep(
    ActorAnchor Origin,
    ActorAnchor Destination,
    string Color,
    decimal WidthPixels,
    int DurationMs,
    decimal TailLength,
    int SegmentCount,
    string Layer) : AnimationStep;

public sealed record ShaderEffectStep(
    string ShaderAssetId,
    ActorAnchor Origin,
    ActorAnchor Destination,
    int DurationMs,
    AnimationEasing Easing,
    string Layer,
    IReadOnlyDictionary<string, ShaderUniformValue> Uniforms) : AnimationStep
{
    public override IEnumerable<string> ReferencedAssetIds()
    {
        yield return ShaderAssetId;
    }
}

public abstract record ShaderUniformValue
{
    public sealed record Number(decimal Value) : ShaderUniformValue;

    public sealed record Color(string Value) : ShaderUniformValue;

    public sealed record Vector(IReadOnlyList<decimal> Values) : ShaderUniformValue;
}

public sealed record ScreenTintStep(
    ActorAnchor Target,
    string Color,
    decimal Opacity,
    int FadeInMs,
    int HoldMs,
    int FadeOutMs,
    string Layer) : AnimationStep;

public sealed record FlashStep(ActorAnchor Target, string Color, int DurationMs, decimal Opacity = 0.7m) : AnimationStep;

public enum ActorAnchor
{
    User,
    Target,
    Scene,
    UserFront,
    UserBack,
    UserBench,
    TargetFront,
    TargetBack,
    TargetCenter,
    TargetBench,
    Field,
    ProjectileOrigin,
}

public enum AnimationEasing
{
    Linear,
    CubicEaseIn,
    CubicEaseOut,
}

public enum SpritePairAxis
{
    Vertical,
    Horizontal,
}

public sealed class ContentValidationException : Exception
{
    public ContentValidationException(string message) : base(message)
    {
    }
}
