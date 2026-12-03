-- Decoy: a sub-entity with its own health pool. The pool lives in the "hp"
-- property of the holder's "decoy" token, so it is part of the battle state
-- (cloned, replayed and hashed like any other state) and never lives in Lua.
local hooks = {}

local function decoy_of(holderId)
  return { combatant = holderId, token = "decoy" }
end

-- True when the combatant actorId is on the other side from the holder.
-- Allies (and the holder itself) are never absorbed or blocked.
local function is_opponent(ctx, actorId, holderId)
  local actor = ctx.combatant(actorId)
  local holder = ctx.combatant(holderId)
  return actor ~= nil and holder ~= nil and actor.sideId ~= holder.sideId
end

local function split_cost(combatant)
  return math.floor(combatant.maxHealth / 4)
end

-- decoy-split, beforeAction: fail when a decoy already stands or the user
-- cannot pay a quarter of its maximum health and survive.
function hooks.check(ctx)
  local user = ctx.combatant(ctx.userId)
  local cost = split_cost(user)
  if ctx.getProperty(decoy_of(user.id), "hp") ~= nil then
    ctx.actionExecution.blockAction("decoy.already-active")
  elseif cost < 1 or user.health <= cost then
    ctx.actionExecution.blockAction("decoy.too-weak")
  end
end

-- decoy-split, afterAction: pay the cost and create the decoy with that pool.
function hooks.create(ctx)
  local user = ctx.combatant(ctx.userId)
  local cost = split_cost(user)
  ctx.ops.dealDamage(user.id, cost, ctx.techniqueId)
  ctx.ops.applyToken({ combatant = user.id }, "decoy", 1, nil, user.id, ctx.techniqueId)
  ctx.ops.setProperty(decoy_of(user.id), "hp", cost)
end

-- decoy token, modifyDamage: an opposing hit on the holder lands on the decoy
-- instead. Each hit of a multi-hit technique is absorbed separately; once the
-- pool is spent the decoy breaks and later hits reach the holder.
function hooks.absorb(ctx)
  local holderId = ctx.sourceOwnerId
  if ctx.targetId ~= holderId or not is_opponent(ctx, ctx.userId, holderId) then
    return
  end

  local decoy = decoy_of(holderId)
  local hp = ctx.getProperty(decoy, "hp")
  local incoming = math.floor(ctx.damage.amount)
  if hp == nil or incoming <= 0 then
    return
  end

  ctx.damage.setAmount(0, "decoy.absorbed")
  if hp > incoming then
    ctx.ops.setProperty(decoy, "hp", hp - incoming)
  else
    ctx.ops.clearToken({ combatant = holderId }, "decoy", "decoy.broken")
  end
end

-- decoy token, beforeTokenApply: tokens that an opponent applies to the holder
-- hit the decoy and are blocked. Self-applied and ally tokens still land.
-- The applier is the proposal's source owner, so an opponent's reaction during
-- the holder's own action is blocked too. When there is no source owner, or it
-- is the holder itself (an effect of a token the holder carries records the
-- holder), the combatant the engine attributes the application to (ctx.userId,
-- e.g. whoever planted that token) decides instead.
function hooks.shield(ctx)
  local holderId = ctx.sourceOwnerId
  local proposal = ctx.tokenApplication
  if proposal == nil then
    return
  end

  local applierId = proposal.sourceOwnerId
  if applierId == nil or applierId == holderId then
    applierId = ctx.userId
  end
  if not is_opponent(ctx, applierId, holderId) then
    return
  end

  if proposal.target.combatant == holderId then
    proposal.cancel("decoy.shielded")
  end
end

return hooks
