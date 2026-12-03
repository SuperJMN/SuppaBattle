using Lua;
using SuppaBattle.Core;

namespace SuppaBattle.Scripting;

/// <summary>
/// Builds the per-invocation <c>ctx</c> object handed to a Lua hook. Every view is a read-only proxy whose fields are
/// read live from the <see cref="IProposalContext"/>; state readers return fresh snapshot tables, so scripts can only
/// change battle state through <c>ctx.ops</c> and the proposal views.
/// </summary>
internal sealed class LuaBattleBindings
{
    private readonly CustomEffectInvocation invocation;
    private readonly IProposalContext context;
    private readonly Action guard;
    private readonly Func<Exception, OperationCanceledException> abort;

    public LuaBattleBindings(
        CustomEffectInvocation invocation,
        IProposalContext context,
        Action guard,
        Func<Exception, OperationCanceledException> abort)
    {
        this.invocation = invocation;
        this.context = context;
        this.guard = guard;
        this.abort = abort;
    }

    private IBattleOperations Operations => context.Operations;

    private BattleState State => Operations.State;

    public LuaFunction CreateMathRandom() => Function("random", null, args =>
    {
        int lower;
        int upper;
        if (args.IsNil(0) && args.IsNil(1))
        {
            throw new LuaRuntimeException(args.State, "math.random requires integer bounds (math.random(m) or math.random(m, n))");
        }

        if (args.IsNil(1))
        {
            lower = 1;
            upper = args.Int(0);
        }
        else
        {
            lower = args.Int(0);
            upper = args.Int(1);
        }

        var span = (long)upper - lower + 1;
        if (span < 1 || span > int.MaxValue)
        {
            throw new LuaRuntimeException(args.State, "bad argument to 'random' (interval is empty or too large)");
        }

        return lower + Operations.RollRandom((int)span);
    });

    public LuaTable CreateContextTable()
    {
        var getters = new Dictionary<string, Func<LuaValue>>(StringComparer.Ordinal)
        {
            ["phase"] = () => LuaValues.Name(context.Phase),
            ["stage"] = () => LuaValues.Name(invocation.Stage),
            ["scriptId"] = () => invocation.ScriptId,
            ["hook"] = () => invocation.HookName,
            ["userId"] = () => context.UserId,
            ["targetId"] = () => LuaValues.String(context.TargetId),
            ["incomingCombatantId"] = () => LuaValues.String(context.IncomingCombatantId),
            ["techniqueId"] = () => LuaValues.String(context.TechniqueId),
            ["sourceOwnerId"] = () => LuaValues.String(context.SourceOwnerId),
            ["sourceSideId"] = () => LuaValues.String(context.SourceSideId),
            ["sourceTokenId"] = () => LuaValues.String(context.SourceTokenId),
            ["sourceTraitId"] = () => LuaValues.String(context.SourceTraitId),
            ["sourceSlotId"] = () => LuaValues.String(context.SourceSlotId),
            ["isSwitchAction"] = () => context.IsSwitchAction,
            ["isContinuationRelease"] = () => context.IsContinuationRelease,
            ["actionHit"] = () => context.ActionHit,
            ["damageDealt"] = () => context.DamageDealt,
            ["hitNumber"] = () => context.HitNumber,
            ["eventTokenId"] = () => LuaValues.String(context.EventTokenId),
            ["damageOrigin"] = () => LuaValues.Origin(context.DamageOrigin),
            ["roundNumber"] = () => State.RoundNumber,
        };

        LuaTable? ops = null;
        LuaTable? actionPlan = null;
        LuaTable? actionExecution = null;
        LuaTable? damage = null;
        LuaTable? statStage = null;
        LuaTable? tokenApplication = null;
        getters["ops"] = () => ops ??= CreateOperationsTable();
        getters["actionPlan"] = () => context.ActionPlan is { } view ? actionPlan ??= CreateActionPlanView(view) : LuaValue.Nil;
        getters["actionExecution"] = () => context.ActionExecution is { } view ? actionExecution ??= CreateActionExecutionView(view) : LuaValue.Nil;
        getters["damage"] = () => context.Damage is { } view ? damage ??= CreateDamageView(view) : LuaValue.Nil;
        getters["statStage"] = () => context.StatStage is { } view ? statStage ??= CreateStatStageView(view) : LuaValue.Nil;
        getters["tokenApplication"] = () => context.TokenApplication is { } view ? tokenApplication ??= CreateTokenApplicationView(view) : LuaValue.Nil;

        return CreateView("ctx", getters, self => new Dictionary<string, LuaFunction>(StringComparer.Ordinal)
        {
            ["combatant"] = Function("combatant", self, args => Combatant(args.String(0))),
            ["combatants"] = Function("combatants", self, _ => LuaValues.Array(State.Combatants.Select(x => x.Id))),
            ["side"] = Function("side", self, args => Side(args.String(0))),
            ["sides"] = Function("sides", self, _ => LuaValues.Array(State.Sides.Select(x => x.Id))),
            ["field"] = Function("field", self, _ => Field()),
            ["getProperty"] = Function("getProperty", self, args => GetProperty(args.Target(0), args.String(1))),
            ["definitionProperties"] = Function("definitionProperties", self, args => DefinitionProperties(args.String(0), args.String(1))),
            ["suppressTraits"] = Function("suppressTraits", self, args =>
            {
                context.SuppressTraits(args.OptionalString(0), args.OptionalString(1), args.OptionalString(2));
                return LuaValue.Nil;
            }),
            ["isTraitSuppressed"] = Function("isTraitSuppressed", self, args =>
                context.IsTraitSuppressed(args.String(0), args.String(1), args.OptionalString(2))),
        });
    }

    private LuaTable CreateOperationsTable() => CreateView("ops", [], self => new Dictionary<string, LuaFunction>(StringComparer.Ordinal)
    {
        ["dealDamage"] = Function("dealDamage", self, args =>
            Operations.DealDamage(args.String(0), args.Int(1), args.OptionalString(2), args.Origin(3))),
        ["heal"] = Function("heal", self, args => Operations.Heal(args.String(0), args.Int(1), args.OptionalString(2))),
        ["defeat"] = Function("defeat", self, args => Operations.Defeat(args.String(0), args.OptionalString(1))),
        ["applyToken"] = Function("applyToken", self, args => Operations.ApplyToken(
            args.Target(0),
            args.String(1),
            args.OptionalInt(2) ?? 1,
            args.OptionalInt(3),
            args.OptionalString(4),
            args.OptionalString(5))),
        ["clearToken"] = Function("clearToken", self, args => Operations.ClearToken(args.Target(0), args.String(1), args.OptionalString(2))),
        ["clearTokensByTag"] = Function("clearTokensByTag", self, args =>
            Operations.ClearTokensByTag(args.String(0), args.String(1), args.OptionalString(2))),
        ["transferTokens"] = Function("transferTokens", self, args => Operations.TransferTokens(args.String(0), args.String(1), args.String(2))),
        ["modifyStatStage"] = Function("modifyStatStage", self, args =>
            Operations.ModifyStatStage(args.String(0), args.String(1), args.Int(2), args.OptionalString(3))),
        ["resetStatStages"] = Function("resetStatStages", self, args =>
        {
            Operations.ResetStatStages(args.String(0));
            return LuaValue.Nil;
        }),
        ["transferStatStages"] = Function("transferStatStages", self, args => Operations.TransferStatStages(args.String(0), args.String(1))),
        ["copyStatStages"] = Function("copyStatStages", self, args => Operations.CopyStatStages(args.String(0), args.String(1))),
        ["stealPositiveStatStages"] = Function("stealPositiveStatStages", self, args =>
            Operations.StealPositiveStatStages(args.String(0), args.String(1), args.OptionalString(2))),
        ["forceSwitch"] = Function("forceSwitch", self, args => Operations.ForceSwitch(
            args.String(0),
            args.IsNil(1) ? ForceSwitchReplacementPolicy.FirstLiving : args.Enum<ForceSwitchReplacementPolicy>(1),
            args.OptionalString(2))),
        ["setTraitSlot"] = Function("setTraitSlot", self, args =>
        {
            Operations.SetTraitSlot(args.String(0), args.String(1), args.String(2));
            return LuaValue.Nil;
        }),
        ["clearTraitSlot"] = Function("clearTraitSlot", self, args => LuaValues.String(Operations.ClearTraitSlot(args.String(0), args.String(1)))),
        ["swapTraitSlot"] = Function("swapTraitSlot", self, args => Operations.SwapTraitSlot(args.String(0), args.String(1), args.String(2))),
        ["setAffinities"] = Function("setAffinities", self, args =>
        {
            Operations.SetAffinities(args.String(0), args.StringList(1));
            return LuaValue.Nil;
        }),
        ["copyForm"] = Function("copyForm", self, args => Operations.CopyForm(args.String(0), args.String(1), args.OptionalString(2))),
        ["addAffinity"] = Function("addAffinity", self, args => Operations.AddAffinity(args.String(0), args.String(1))),
        ["clearAffinity"] = Function("clearAffinity", self, args => Operations.ClearAffinity(args.String(0), args.String(1))),
        ["modifyResource"] = Function("modifyResource", self, args => Operations.ModifyResource(args.String(0), args.String(1), args.Int(2))),
        ["setTechniqueLock"] = Function("setTechniqueLock", self, args =>
        {
            Operations.SetTechniqueLock(args.String(0), args.String(1), args.String(2));
            return LuaValue.Nil;
        }),
        ["clearTechniqueLock"] = Function("clearTechniqueLock", self, args =>
        {
            Operations.ClearTechniqueLock(args.String(0), args.String(1));
            return LuaValue.Nil;
        }),
        ["setPendingTechnique"] = Function("setPendingTechnique", self, args =>
        {
            Operations.SetPendingTechnique(args.String(0), args.OptionalString(1));
            return LuaValue.Nil;
        }),
        ["setProperty"] = Function("setProperty", self, args => Operations.SetProperty(args.Target(0), args.String(1), args.Property(2))),
        ["clearProperty"] = Function("clearProperty", self, args => Operations.ClearProperty(args.Target(0), args.String(1))),
        ["rollRandom"] = Function("rollRandom", self, args => Operations.RollRandom(args.Int(0))),
        ["emitEvent"] = Function("emitEvent", self, args =>
        {
            Operations.EmitEvent(
                args.Enum<BattleEventKind>(0),
                args.OptionalString(1),
                args.OptionalString(2),
                args.OptionalString(3),
                args.OptionalString(4),
                args.OptionalInt(5));
            return LuaValue.Nil;
        }),
    });

    private LuaTable CreateActionPlanView(IActionPlanProposal view) => CreateView(
        "actionPlan",
        new Dictionary<string, Func<LuaValue>>(StringComparer.Ordinal)
        {
            ["priority"] = () => view.Priority,
            ["actionStat"] = () => view.ActionStat,
            ["reverseActionOrder"] = () => view.ReverseActionOrder,
        },
        self => new Dictionary<string, LuaFunction>(StringComparer.Ordinal)
        {
            ["modifyPriority"] = Procedure("modifyPriority", self, args => view.ModifyPriority(args.Int(0))),
            ["setPriority"] = Procedure("setPriority", self, args => view.SetPriority(args.Int(0))),
            ["scaleActionStat"] = Procedure("scaleActionStat", self, args => view.ScaleActionStat(args.Decimal(0))),
            ["setActionStat"] = Procedure("setActionStat", self, args => view.SetActionStat(args.Int(0))),
            ["setReverseActionOrder"] = Procedure("setReverseActionOrder", self, args => view.SetReverseActionOrder(args.OptionalBoolean(0) ?? true)),
        });

    private LuaTable CreateActionExecutionView(IActionExecutionProposal view) => CreateView(
        "actionExecution",
        new Dictionary<string, Func<LuaValue>>(StringComparer.Ordinal)
        {
            ["isBlocked"] = () => view.IsBlocked,
            ["blockDetailId"] = () => LuaValues.String(view.BlockDetailId),
            ["accuracyMultiplier"] = () => LuaValues.Number(view.AccuracyMultiplier),
            ["chanceMultiplier"] = () => LuaValues.Number(view.ChanceMultiplier),
            ["hitCount"] = () => view.HitCount,
            ["criticalStage"] = () => view.CriticalStage,
            ["resourceCost"] = () => view.ResourceCost,
            ["effectiveBasePower"] = () => LuaValues.Number(view.EffectiveBasePower),
            ["techniqueAffinityOverride"] = () => LuaValues.String(view.TechniqueAffinityOverride),
            ["effectiveTechniqueAffinityId"] = () => LuaValues.String(view.EffectiveTechniqueAffinityId),
            ["offenseStatOverrideId"] = () => LuaValues.String(view.OffenseStatOverrideId),
            ["offenseStatOverrideActor"] = () => LuaValues.Name(view.OffenseStatOverrideActor),
            ["defenseStatOverrideId"] = () => LuaValues.String(view.DefenseStatOverrideId),
            ["defenseStatOverrideActor"] = () => LuaValues.Name(view.DefenseStatOverrideActor),
            ["redirectTargetId"] = () => LuaValues.String(view.RedirectTargetId),
        },
        self => new Dictionary<string, LuaFunction>(StringComparer.Ordinal)
        {
            ["blockAction"] = Procedure("blockAction", self, args => view.BlockAction(args.OptionalString(0))),
            ["scaleAccuracy"] = Procedure("scaleAccuracy", self, args => view.ScaleAccuracy(args.Decimal(0))),
            ["scaleChance"] = Procedure("scaleChance", self, args => view.ScaleChance(args.Decimal(0))),
            ["setHitCount"] = Procedure("setHitCount", self, args => view.SetHitCount(args.Int(0))),
            ["modifyCriticalStage"] = Procedure("modifyCriticalStage", self, args => view.ModifyCriticalStage(args.Int(0))),
            ["modifyResourceCost"] = Procedure("modifyResourceCost", self, args => view.ModifyResourceCost(args.Int(0))),
            ["setResourceCost"] = Procedure("setResourceCost", self, args => view.SetResourceCost(args.Int(0))),
            ["setBasePower"] = Procedure("setBasePower", self, args => view.SetBasePower(args.Int(0))),
            ["overrideTechniqueAffinity"] = Procedure("overrideTechniqueAffinity", self, args => view.OverrideTechniqueAffinity(args.String(0))),
            ["overrideOffenseStat"] = Procedure("overrideOffenseStat", self, args =>
                view.OverrideOffenseStat(args.String(0), args.IsNil(1) ? ActorSelector.User : args.Enum<ActorSelector>(1))),
            ["overrideDefenseStat"] = Procedure("overrideDefenseStat", self, args =>
                view.OverrideDefenseStat(args.String(0), args.IsNil(1) ? ActorSelector.Target : args.Enum<ActorSelector>(1))),
            ["bypassTokenTag"] = Procedure("bypassTokenTag", self, args =>
                view.BypassTokenTag(args.String(0), args.OptionalDecimal(1), args.OptionalString(2))),
            ["redirectTarget"] = Procedure("redirectTarget", self, args => view.RedirectTarget(args.String(0), args.OptionalString(1))),
        });

    private LuaTable CreateDamageView(IDamageProposal view) => CreateView(
        "damage",
        new Dictionary<string, Func<LuaValue>>(StringComparer.Ordinal)
        {
            ["amount"] = () => LuaValues.Number(view.Amount),
            ["canCancel"] = () => view.CanCancel,
            ["isCancelled"] = () => view.IsCancelled,
            ["cancelDetailId"] = () => LuaValues.String(view.CancelDetailId),
            ["origin"] = () => LuaValues.Origin(view.Origin),
        },
        self => new Dictionary<string, LuaFunction>(StringComparer.Ordinal)
        {
            ["scale"] = Procedure("scale", self, args => view.Scale(args.Decimal(0), args.OptionalString(1))),
            ["setAmount"] = Procedure("setAmount", self, args => view.SetAmount(args.Decimal(0), args.OptionalString(1))),
            ["preserveHealthFloor"] = Procedure("preserveHealthFloor", self, args =>
                view.PreserveHealthFloor(args.String(0), args.Int(1), args.OptionalString(2))),
            ["cancel"] = Procedure("cancel", self, args => view.Cancel(args.OptionalString(0))),
        });

    private LuaTable CreateStatStageView(IStatStageProposal view) => CreateView(
        "statStage",
        new Dictionary<string, Func<LuaValue>>(StringComparer.Ordinal)
        {
            ["statId"] = () => view.StatId,
            ["delta"] = () => view.Delta,
            ["isCancelled"] = () => view.IsCancelled,
            ["cancelDetailId"] = () => LuaValues.String(view.CancelDetailId),
        },
        self => new Dictionary<string, LuaFunction>(StringComparer.Ordinal)
        {
            ["scaleDelta"] = Procedure("scaleDelta", self, args => view.ScaleDelta(args.Decimal(0))),
            ["setDelta"] = Procedure("setDelta", self, args => view.SetDelta(args.Int(0))),
            ["cancel"] = Procedure("cancel", self, args => view.Cancel(args.OptionalString(0))),
        });

    private LuaTable CreateTokenApplicationView(ITokenApplicationProposal view) => CreateView(
        "tokenApplication",
        new Dictionary<string, Func<LuaValue>>(StringComparer.Ordinal)
        {
            ["tokenId"] = () => view.TokenId,
            ["target"] = () => Target(view.Target),
            ["sourceOwnerId"] = () => LuaValues.String(view.SourceOwnerId),
            ["isCancelled"] = () => view.IsCancelled,
            ["cancelDetailId"] = () => LuaValues.String(view.CancelDetailId),
        },
        self => new Dictionary<string, LuaFunction>(StringComparer.Ordinal)
        {
            ["cancel"] = Procedure("cancel", self, args => view.Cancel(args.OptionalString(0))),
        });

    private LuaValue Combatant(string id)
    {
        var combatant = FindCombatant(id);
        if (combatant is null)
        {
            return LuaValue.Nil;
        }

        var table = new LuaTable(0, 24);
        table["id"] = combatant.Id;
        table["archetypeId"] = combatant.ArchetypeId;
        table["displayName"] = combatant.DisplayName;
        table["sideId"] = combatant.SideId;
        table["health"] = combatant.CurrentHealth;
        table["maxHealth"] = combatant.MaxHealth(Operations.Ruleset.StatSchema.Health);
        table["isDefeated"] = combatant.IsDefeated;
        table["isActive"] = State.IsActiveCombatant(combatant.Id);
        table["affinities"] = LuaValues.Array(combatant.AffinityIds);
        table["techniques"] = LuaValues.Array(combatant.TechniqueIds);
        table["stats"] = LuaValues.Map(combatant.Stats, x => x);
        table["effectiveStats"] = LuaValues.Map(
            combatant.Stats.Keys.ToDictionary(x => x, combatant.GetEffectiveStat, StringComparer.OrdinalIgnoreCase),
            x => x);
        table["statStages"] = LuaValues.Map(combatant.StatStages, x => x);
        table["traits"] = LuaValues.Map(combatant.TraitsBySlot, x => x);
        table["resources"] = LuaValues.Map(combatant.TechniqueResources, x => x);
        table["techniqueLocks"] = LuaValues.Map(combatant.TechniqueLocks, x => x);
        table["tokens"] = LuaValues.Tokens(combatant.Tokens);
        table["properties"] = LuaValues.Properties(combatant.Properties);
        table["pendingTechniqueId"] = LuaValues.String(combatant.PendingTechniqueId);
        table["lastTechniqueId"] = LuaValues.String(combatant.LastTechniqueId);
        return table;
    }

    private LuaValue Side(string id)
    {
        var side = FindSide(id);
        if (side is null)
        {
            return LuaValue.Nil;
        }

        var table = new LuaTable(0, 4);
        table["id"] = side.Id;
        table["activeCombatantId"] = side.ActiveCombatantId;
        table["tokens"] = LuaValues.Tokens(side.Tokens);
        table["properties"] = LuaValues.Properties(side.Properties);
        return table;
    }

    private LuaTable Field()
    {
        var table = new LuaTable(0, 3);
        table["roundNumber"] = State.RoundNumber;
        table["tokens"] = LuaValues.Tokens(State.FieldTokens);
        table["properties"] = LuaValues.Properties(State.Properties);
        return table;
    }

    private LuaValue GetProperty(BattleTarget target, string key)
    {
        IReadOnlyDictionary<string, PropertyValue>? bag = target.Scope switch
        {
            BattleTargetScope.Combatant => FindCombatant(target.TargetId!) is { } combatant
                ? TokenOrOwner(combatant.Tokens, target.TokenId, combatant.Properties)
                : null,
            BattleTargetScope.Side => FindSide(target.TargetId!) is { } side
                ? TokenOrOwner(side.Tokens, target.TokenId, side.Properties)
                : null,
            _ => TokenOrOwner(State.FieldTokens, target.TokenId, State.Properties),
        };

        return bag is not null && bag.TryGetValue(key.Trim(), out var value) ? LuaValues.Property(value) : LuaValue.Nil;
    }

    private static IReadOnlyDictionary<string, PropertyValue>? TokenOrOwner(
        IEnumerable<StateToken> tokens,
        string? tokenId,
        IReadOnlyDictionary<string, PropertyValue> ownerProperties) =>
        tokenId is null
            ? ownerProperties
            : tokens.FirstOrDefault(x => string.Equals(x.Id, tokenId, StringComparison.OrdinalIgnoreCase))?.Properties;

    private LuaValue DefinitionProperties(string kind, string id)
    {
        var ruleset = Operations.Ruleset;
        var trimmed = id.Trim();
        IReadOnlyDictionary<string, PropertyValue>? properties = kind.Trim().ToLowerInvariant() switch
        {
            "technique" => ruleset.TryGetTechnique(trimmed, out var technique) ? technique.Properties : null,
            "trait" => ruleset.FindTrait(trimmed)?.Properties,
            "token" => ruleset.FindToken(trimmed)?.Properties,
            "archetype" => ruleset.CombatantArchetypes
                .FirstOrDefault(x => string.Equals(x.Id, trimmed, StringComparison.OrdinalIgnoreCase))?.Properties,
            "statprofile" => ruleset.StatProfiles
                .FirstOrDefault(x => string.Equals(x.Id, trimmed, StringComparison.OrdinalIgnoreCase))?.Properties,
            _ => throw new ArgumentException(
                $"Unknown definition kind '{kind}' (expected technique, trait, token, archetype or statProfile).",
                nameof(kind)),
        };

        return properties is null ? LuaValue.Nil : LuaValues.Properties(properties);
    }

    private CombatantState? FindCombatant(string id) =>
        State.Combatants.FirstOrDefault(x => string.Equals(x.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    private BattleSideState? FindSide(string id) =>
        State.Sides.FirstOrDefault(x => string.Equals(x.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    private static LuaTable Target(BattleTarget target)
    {
        var table = new LuaTable(0, 2);
        switch (target.Scope)
        {
            case BattleTargetScope.Combatant:
                table["combatant"] = target.TargetId!;
                break;
            case BattleTargetScope.Side:
                table["side"] = target.TargetId!;
                break;
            default:
                table["field"] = true;
                break;
        }

        if (target.TokenId is not null)
        {
            table["token"] = target.TokenId;
        }

        return table;
    }

    private LuaTable CreateView(
        string name,
        Dictionary<string, Func<LuaValue>> getters,
        Func<LuaTable, Dictionary<string, LuaFunction>> createMethods)
    {
        var view = new LuaTable();
        var methods = createMethods(view);
        var metatable = new LuaTable(0, 3);
        metatable["__index"] = new LuaFunction($"{name}.__index", (call, _) =>
        {
            guard();
            var key = call.ArgumentCount > 1 ? call.Arguments[1] : LuaValue.Nil;
            LuaValue result = LuaValue.Nil;
            if (key.Type == LuaValueType.String)
            {
                var member = key.Read<string>();
                if (methods.TryGetValue(member, out var method))
                {
                    result = method;
                }
                else if (getters.TryGetValue(member, out var getter))
                {
                    result = getter();
                }
            }

            return new ValueTask<int>(call.Return(result));
        });
        metatable["__newindex"] = new LuaFunction($"{name}.__newindex", (call, _) =>
            throw new LuaRuntimeException(call.State, $"attempt to modify read-only view '{name}'"));
        metatable["__metatable"] = false;
        view.Metatable = metatable;
        return view;
    }

    private LuaFunction Procedure(string name, LuaTable self, Action<LuaArguments> body) => Function(name, self, args =>
    {
        body(args);
        return LuaValue.Nil;
    });

    private LuaFunction Function(string name, LuaTable? self, Func<LuaArguments, LuaValue> body) => new(name, (call, _) =>
    {
        guard();
        LuaValue result;
        try
        {
            result = body(new LuaArguments(call, self, name));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException or OverflowException)
        {
            // Invalid engine arguments and out-of-phase proposal calls become ordinary (catchable) Lua errors.
            throw new LuaRuntimeException(call.State, $"{name}: {ex.Message}");
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or LuaRuntimeException))
        {
            // Any other host failure (an engine defect, OutOfMemoryException, ...) aborts the whole script call chain
            // and reaches the engine caller unchanged instead of being observable through pcall.
            throw abort(ex);
        }

        return new ValueTask<int>(call.Return(result));
    });
}
