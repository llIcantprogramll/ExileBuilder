-- ExileBuilder engine bridge
--
-- Runs Path of Building Community's calculation engine without its window and
-- answers JSON requests, one per line, on stdin/stdout.
--
-- Must be started with the working directory set to PoB's `src` folder.
-- Environment variables (all optional):
--   EXILEBUILDER_POB_RUNTIME  path to PoB's `runtime` folder (default ../runtime)
--   EXILEBUILDER_LUA_CPATH    extra package.cpath entries for native modules (lua-utf8)
--
-- Request:  {"id": 1, "method": "build.loadXml", "params": {"xml": "..."}}
-- Response: {"id": 1, "result": {...}}  or  {"id": 1, "error": {"message": "..."}}
-- On start the bridge writes {"event": "ready", "result": {...engine info...}}.
--
-- Based on PoB's src/HeadlessWrapper.lua (MIT licence, Path of Building Community).

---@diagnostic disable: lowercase-global

local protocolOut = io.stdout
local logOut = io.stderr

-- Everything PoB prints goes to stderr so stdout carries only protocol lines.
print = function(...)
	local parts = { }
	for i = 1, select("#", ...) do
		parts[#parts + 1] = tostring(select(i, ...))
	end
	logOut:write(table.concat(parts, "\t"), "\n")
	logOut:flush()
end

-- The ExileBuilder engine host sets these as globals; env vars are a fallback for
-- running the bridge directly under luajit.
local runtimePath = EXILEBUILDER_POB_RUNTIME or os.getenv("EXILEBUILDER_POB_RUNTIME") or "../runtime"
local extraCPath = EXILEBUILDER_LUA_CPATH or os.getenv("EXILEBUILDER_LUA_CPATH") or ""
package.path = runtimePath .. "/lua/?.lua;" .. runtimePath .. "/lua/?/init.lua;" .. package.path
package.cpath = extraCPath .. ";" .. runtimePath .. "/?.dll;" .. package.cpath

-- PoB reads command-line arguments from `arg`; give it none, so it doesn't
-- try to download a build or treat the bridge's own arguments as a link.
arg = { }

-- SimpleGraphic API stubs that PoB ships for headless use, then real versions
-- of the ones the calculations need (Inflate/Deflate for timeless jewel data).
local scriptDir = debug.getinfo(1, "S").source:match("^@(.*[/\\])") or "./"
dofile("_SimpleGraphic.def.lua")
dofile(scriptDir .. "natives.lua")

function GetVirtualScreenSize()
	return 1920, 1080
end

__callbackTable__ = { }

function runCallback(name, ...)
	if __callbackTable__[name] then
		return __callbackTable__[name](...)
	elseif __mainObject__ and __mainObject__[name] then
		return __mainObject__[name](__mainObject__, ...)
	end
end

local realRequire = require
function require(name)
	-- PoB only needs lcurl for downloads; the engine doesn't.
	if name == "lcurl.safe" then
		return
	end
	return realRequire(name)
end

local json = realRequire("dkjson")

-- dkjson writes an empty Lua table as [] unless it's marked as an object; the
-- app expects {} for tables keyed by name or id, even when they're empty.
local objectMeta = { __jsontype = "object" }
local function asObject(t)
	return setmetatable(t or { }, objectMeta)
end

local function send(message)
	protocolOut:write(json.encode(message), "\n")
	protocolOut:flush()
end

dofile("Launch.lua")
runCallback("OnInit")
runCallback("OnFrame") -- one frame lets PoB finish initialising

if __mainObject__.promptMsg then
	send({ event = "fatal", error = { message = tostring(__mainObject__.promptMsg) } })
	return
end

local main = __mainObject__.main

local function currentBuild()
	return main.modes["BUILD"]
end

-- JSON has no infinity or NaN; PoB uses math.huge for things like immunity.
local function cleanNumber(value)
	if value ~= value then
		return "NaN"
	elseif value == math.huge then
		return "Infinity"
	elseif value == -math.huge then
		return "-Infinity"
	end
	return value
end

-- A skill's flags (attack, spell, notAverage...). PoE2 keeps them on the active effect's stat set.
local function skillFlagsOf(skill)
	local effect = skill and skill.activeEffect
	return (effect and effect.statSet and effect.statSet.skillFlags) or (skill and skill.skillFlags) or { }
end

local function matchFlags(reqFlags, notFlags, flags)
	flags = flags or { }
	if type(reqFlags) == "string" then
		reqFlags = { reqFlags }
	end
	for _, flag in ipairs(reqFlags or { }) do
		if not flags[flag] then
			return false
		end
	end
	if type(notFlags) == "string" then
		notFlags = { notFlags }
	end
	for _, flag in ipairs(notFlags or { }) do
		if flags[flag] then
			return false
		end
	end
	return true
end

-- PoB's own text for a stat value (e.g. "600%", "1,234.5"), without colour codes.
local function formatStat(build, statData, value, overCap)
	local ok, text = pcall(build.FormatStat, build, statData, value, overCap)
	if not ok or type(text) ~= "string" then
		return nil
	end
	return (text:gsub("%^x%x%x%x%x%x%x", ""):gsub("%^%d", ""))
end

-- PoB appends a grey "(suffix)" to some stats, e.g. "inf (Immune)" for max hit.
local function withSuffix(text, statData, value, output)
	if not text or not statData.suffix then
		return text
	end
	if statData.suffixCondFunc and not statData.suffixCondFunc(value, output) then
		return text
	end
	local suffix = statData.suffix
	if type(suffix) == "function" then
		suffix = suffix(value, output)
	end
	return suffix and (text .. " (" .. suffix .. ")") or text
end

-- The stats PoB shows in its sidebar, using the same rules PoB uses to decide
-- which rows appear (see buildMode:AddDisplayStatList in Modules/Build.lua).
local function actorStats(build, actor, statList, actorName, rows)
	local output = actor.output
	-- PoB separates the sidebar's groups (offence, attributes, life...) with empty entries.
	local group = 1
	for _, statData in ipairs(statList) do
		if not statData.stat and not statData.label then group = group + 1 end
		if statData.stat and matchFlags(statData.flag, statData.notFlag, skillFlagsOf(actor.mainSkill)) then
			local value = output[statData.stat]
			if value and statData.childStat then
				value = value[statData.childStat]
			end
			local shown = value and ((statData.condFunc and statData.condFunc(value, output)) or (not statData.condFunc and value ~= 0))
			if shown and not statData.hideStat then
				if statData.stat == "SkillDPS" then
					for _, skill in ipairs(value) do
						rows[#rows + 1] = {
							actor = actorName,
							stat = "SkillDPS",
							label = (skill.count >= 2 and (skill.count .. "x ") or "") .. skill.name,
							value = cleanNumber(skill.dps * skill.count),
							fmt = ".1f",
							display = formatStat(build, { fmt = ".1f" }, skill.dps * skill.count),
							group = group,
						}
					end
				elseif type(value) == "number" then
					local overCap = statData.overCapStat and output[statData.overCapStat] or nil
					if overCap and statData.overCapStatCondFunc and not statData.overCapStatCondFunc(value, output) then
						overCap = nil
					end
					local okKey, breakdownKey = pcall(build.GetStatBreakdownKey, build, statData, actorName)
					rows[#rows + 1] = {
						actor = actorName,
						hasBreakdown = (okKey and breakdownKey) and true or nil,
						stat = statData.stat .. (statData.childStat and ("." .. statData.childStat) or ""),
						label = statData.label,
						value = cleanNumber(value),
						fmt = statData.fmt,
						display = withSuffix(formatStat(build, statData, value, overCap), statData, value, output),
						group = group,
					}
				end
			end
		end
	end
end

-- The player's stats, then the minion's (if the main skill has one), as PoB's
-- sidebar shows them.
local function sidebarStats(build)
	local rows = { }
	local env = build.calcsTab.mainEnv
	if env.minion then
		actorStats(build, env.minion, build.minionDisplayStats, "minion", rows)
	end
	actorStats(build, env.player, build.displayStats, "player", rows)
	return rows
end

local function mainSkillName(build)
	local mainSkill = build.calcsTab.mainEnv.player.mainSkill
	local effect = mainSkill and mainSkill.activeEffect
	return effect and effect.grantedEffect and effect.grantedEffect.name or nil
end

local function summary(build)
	return {
		className = build.spec.curClassName,
		ascendancy = build.spec.curAscendClassName,
		level = build.characterLevel,
		treeVersion = build.spec.treeVersion,
		mainSkill = mainSkillName(build),
		stats = sidebarStats(build),
	}
end

local methods = { }

methods["engine.info"] = function()
	return {
		pobVersion = launch.versionNumber,
		pobBranch = launch.versionBranch,
		latestTreeVersion = latestTreeVersion,
		game = IS_POE2 and "poe2" or "poe1",
	}
end

methods["build.new"] = function()
	main:SetMode("BUILD", false, "New build")
	runCallback("OnFrame")
	local build = currentBuild()
	build.spec:ResetUndo()
	build.skillsTab:ResetUndo()
	build.itemsTab:ResetUndo()
	build.configTab:ResetUndo()
	return summary(build)
end

-- Imports a character from pathofexile.com into a new build with PoB's own
-- Import tab code (ImportPassiveTreeAndJewels, then ImportItemsAndSkills, with
-- "delete jewels/items/skills" on, as for a fresh import). Give either
-- params.character, the character JSON as GGG's API returns it (optionally
-- wrapped in { "character": ... }), or the three public-profile downloads:
-- params.listEntry (the character's entry from character-window/get-characters),
-- params.passives (get-passive-skills) and params.items (get-items). The
-- public-profile downloads are combined exactly as PoB's DownloadPassiveTree and
-- DownloadItems do.
methods["build.importCharacter"] = function(params)
	local function userError(message) error({ user = message }, 0) end
	local function decode(text, what)
		local value, _, err = json.decode(text or "")
		if type(value) ~= "table" then
			userError("Path of Exile's " .. what .. " couldn't be read" .. (err and (": " .. tostring(err)) or ""))
		end
		return value
	end
	local charData, accountImport
	if params.character then
		charData = decode(params.character, "character data")
		if charData.character then charData = charData.character end
	else
		charData = decode(params.listEntry, "character list")
		local passives = decode(params.passives, "passive tree")
		local items = decode(params.items, "item list")
		charData.passives = passives
		charData.jewels = passives.items
		charData.equipment = items.items
		charData.guardian = items.guardian
		accountImport = true
	end
	if type(charData.passives) ~= "table" then userError("Path of Exile didn't send this character's passive tree.") end

	main:SetMode("BUILD", false, charData.name or "Imported character")
	runCallback("OnFrame")
	local build = currentBuild()
	if accountImport then
		-- Account-name imports omit quest choices, so keep the build's current values (as PoB does).
		charData.passives.bandit_choice = charData.passives.bandit_choice or build.configTab.input.bandit
		charData.passives.pantheon_major = charData.passives.pantheon_major or build.configTab.input.pantheonMajorGod
		charData.passives.pantheon_minor = charData.passives.pantheon_minor or build.configTab.input.pantheonMinorGod
	end
	local importTab = build.importTab
	importTab:ImportPassiveTreeAndJewels(charData, true)
	runCallback("OnFrame")
	if type(charData.equipment) == "table" then
		importTab:ImportItemsAndSkills(charData, true, true, false)
	end
	build.buildFlag = true
	runCallback("OnFrame")
	if __mainObject__.promptMsg then
		local message = __mainObject__.promptMsg
		__mainObject__.promptMsg = nil
		error(message, 0)
	end
	build.spec:ResetUndo()
	build.skillsTab:ResetUndo()
	build.itemsTab:ResetUndo()
	build.configTab:ResetUndo()
	local result = summary(build)
	result.characterName = charData.name
	result.league = charData.league
	return result
end

methods["build.loadXml"] = function(params)
	assert(type(params.xml) == "string" and params.xml ~= "", "params.xml is required")
	main:SetMode("BUILD", false, params.name or "", params.xml)
	runCallback("OnFrame")
	if __mainObject__.promptMsg then
		-- PoB hit an error while loading; report it and clear PoB's error screen.
		local message = __mainObject__.promptMsg
		__mainObject__.promptMsg = nil
		error(message, 0)
	end
	local build = currentBuild()
	assert(build and build.calcsTab and build.calcsTab.mainOutput, "PoB could not load this build")
	-- PoB records each tab's first undo state partway through loading, before
	-- jewels and other items are fully set up, so undoing back to it gives
	-- different numbers. Start every undo history from the fully loaded build.
	build.spec:ResetUndo()
	build.skillsTab:ResetUndo()
	build.itemsTab:ResetUndo()
	build.configTab:ResetUndo()
	return summary(build)
end

methods["build.stats"] = function()
	return summary(currentBuild())
end

-- Raw values from PoB's main output table, for regression checks.
methods["build.output"] = function(params)
	local output = currentBuild().calcsTab.mainOutput
	local result = { }
	if params.keys then
		for _, key in ipairs(params.keys) do
			local value = output[key]
			if type(value) == "number" then
				value = cleanNumber(value)
			elseif type(value) ~= "string" and type(value) ~= "boolean" then
				value = nil
			end
			result[key] = value
		end
	else
		for key, value in pairs(output) do
			if type(value) == "number" then
				result[key] = cleanNumber(value)
			end
		end
	end
	return result
end

methods["build.exportXml"] = function()
	return { xml = currentBuild():SaveDB("export") }
end

-- Passive tree layout for the current build's tree version, as PoB computes it:
-- node positions, types, names and stats, and the links PoB draws between them
-- (straight lines, or arcs for nodes on the same orbit of the same group).
local function isDrawable(node)
	return node.x and node.y and not node.isProxy and not (node.group and node.group.isProxy)
end

methods["tree.data"] = function()
	local tree = currentBuild().spec.tree
	local nodes, links = { }, { }
	local minX, minY, maxX, maxY = math.huge, math.huge, -math.huge, -math.huge
	for id, node in pairs(tree.nodes) do
		if isDrawable(node) then
			nodes[#nodes + 1] = {
				id = id,
				x = node.x,
				y = node.y,
				type = node.type,
				name = node.dn,
				stats = node.sd,
				ascendancy = node.ascendancyName,
				classStart = node.classStartIndex,
				group = node.g,
				orbit = node.o,
			}
			minX, minY = math.min(minX, node.x), math.min(minY, node.y)
			maxX, maxY = math.max(maxX, node.x), math.max(maxY, node.y)
		end
	end
	local function linkable(node, other)
		return other and node ~= other and isDrawable(node) and isDrawable(other)
			and node.type ~= "ClassStart" and other.type ~= "ClassStart"
			and node.type ~= "Mastery" and other.type ~= "Mastery"
			and not node.classesStart and not other.classesStart
			and node.ascendancyName == other.ascendancyName
	end
	-- An arc around (cx, cy) from node to other, in the tree's angle convention (x = cx + sin(a)r,
	-- y = cy - cos(a)r), the short way round; nil if that's more than half a circle.
	local function arcBetween(node, other, cx, cy, r)
		local a1 = math.atan2(node.x - cx, -(node.y - cy))
		local a2 = math.atan2(other.x - cx, -(other.y - cy))
		if a1 > a2 then a1, a2 = a2, a1 end
		local sweep = a2 - a1
		if sweep >= math.pi then a1, sweep = a2, math.pi * 2 - sweep end
		if sweep > math.pi then return nil end
		return { cx = cx, cy = cy, r = r, start = a1, sweep = sweep }
	end
	local scale = tree.scaleImage or 1
	local seen = { }
	for id, node in pairs(tree.nodes) do
		if node.connections then
			-- Path of Exile 2's tree data: connections with an orbit (PassiveTreeClass:BuildConnector).
			for _, connection in pairs(node.connections) do
				local other = tree.nodes[tonumber(connection.id)]
				local key = other and (math.min(id, other.id) .. ":" .. math.max(id, other.id))
				if linkable(node, other) and not seen[key] then
					seen[key] = true
					local link = { a = id, b = other.id }
					local orbit = connection.orbit or 0
					local r = tree.orbitRadii[math.abs(orbit) + 1]
					if orbit ~= 0 and r then
						r = r * scale
						local dx, dy = other.x - node.x, other.y - node.y
						local dist = math.sqrt(dx * dx + dy * dy)
						if dist > 0 and dist < r * 2 then
							local perp = math.sqrt(r * r - dist * dist / 4) * (orbit > 0 and 1 or -1)
							link.arc = arcBetween(node, other, node.x + dx / 2 + perp * (dy / dist), node.y + dy / 2 - perp * (dx / dist), r)
						end
					elseif node.g == other.g and node.o == other.o and node.o > 0 and node.group then
						link.arc = arcBetween(node, other, node.group.x * scale, node.group.y * scale, tree.orbitRadii[node.o + 1] * scale)
					end
					links[#links + 1] = link
				end
			end
		end
		for _, otherId in pairs(node.out or { }) do
			local other = tree.nodes[tonumber(otherId)]
			if linkable(node, other) then
				local link = { a = id, b = other.id }
				-- Same rule as PassiveTreeClass:BuildConnector: an arc when both nodes
				-- share a group and orbit and are less than half a circle apart.
				if node.g == other.g and node.o == other.o and node.o > 0 then
					local a1, a2 = node.angle, other.angle
					if a1 > a2 then a1, a2 = a2, a1 end
					local sweep = a2 - a1
					if sweep >= math.pi then
						a1, sweep = a2, math.pi * 2 - sweep
					end
					if sweep <= math.pi then
						link.arc = {
							cx = node.group.x,
							cy = node.group.y,
							r = tree.orbitRadii[node.o + 1],
							start = a1,
							sweep = sweep,
						}
					end
				end
				links[#links + 1] = link
			end
		end
	end
	local classes = { }
	for index, class in pairs(tree.classes) do
		local ascendancies = { }
		for _, ascend in pairs(class.classes or { }) do
			ascendancies[#ascendancies + 1] = ascend.name
		end
		classes[#classes + 1] = { index = index, name = class.name, startNodeId = class.startNodeId, ascendancies = ascendancies }
	end
	return {
		treeVersion = tree.treeVersion,
		bounds = { minX = minX, minY = minY, maxX = maxX, maxY = maxY },
		nodes = nodes,
		links = links,
		classes = classes,
	}
end


-- ---- Tree art -------------------------------------------------------------
-- Which picture PoB draws for each node, frame, group background and
-- ascendancy, following PassiveTreeViewClass:Draw. PoB's headless mode never
-- loads the images, so pictures are described by file (relative to PoB's src
-- folder) and, for sprite-sheet tiles, the tile's pixel rectangle. PoB draws a
-- picture w pixels wide as w * 1.33 * 2 tree units, centred on its position.

local function fileExists(path)
	local f = io.open(path, "rb")
	if f then f:close() return true end
	return false
end

local function treeArt(tree)
	local images = asObject() -- only the pictures used
	local sheetTiles = { }   -- every sprite-sheet tile
	local spriteKeys = { }   -- PoB sprite table -> image key
	for spriteType, data in pairs(tree.skillSprites or { }) do
		-- Same choice of zoom level as PassiveTreeClass:Init.
		local sheet = data
		if tree.imageZoomLevels then
			local version = treeVersions and treeVersions[tree.treeVersion]
			if version and version.num >= 3.19 then
				sheet = data[0.3835] or data[1]
			else
				sheet = data[#data]
			end
		end
		if sheet and sheet.filename and sheet.coords then
			local file = sheet.filename:gsub("%?%x+$", ""):gsub(".*/", "")
			local path = "TreeData/" .. tree.treeVersion .. "/" .. file
			if not fileExists(path) and fileExists("TreeData/" .. file) then path = "TreeData/" .. file end
			for name, c in pairs(sheet.coords) do
				local key = spriteType .. ":" .. name
				local function last(v) return type(v) == "table" and v[#v] or v end
				sheetTiles[key] = { file = path, x = last(c.x), y = last(c.y), w = last(c.w), h = last(c.h) }
				local entry = tree.spriteMap[name] and tree.spriteMap[name][spriteType]
				if entry then spriteKeys[entry] = key end
			end
		end
	end
	local assetKeys = { }
	local function asset(name)
		if not name then return nil end
		if assetKeys[name] ~= nil then return assetKeys[name] or nil end
		local data = tree.assets[name]
		local key = data and spriteKeys[data]
		if key then images[key] = sheetTiles[key] end
		if not key and data then
			for _, path in ipairs({ "TreeData/" .. name .. ".png", "TreeData/" .. tree.treeVersion .. "/" .. name .. ".png" }) do
				if fileExists(path) then
					key = "asset:" .. name
					images[key] = { file = path }
					break
				end
			end
		end
		assetKeys[name] = key or false
		return key
	end
	local function sprite(entry)
		local key = entry and spriteKeys[entry]
		if key then images[key] = sheetTiles[key] end
		return key
	end

	local function frames(node)
		local result = asObject()
		for _, state in ipairs({ "unalloc", "path", "alloc" }) do
			local name = node.overlay and node.overlay[state .. (node.ascendancyName and "Ascend" or "") .. (node.isBlighted and "Blighted" or "")]
			if name and node.ascendancyName then
				local prefix = node.bloodlineOverlayPrefix or (tree.bloodlineSpritePrefixes and tree.bloodlineSpritePrefixes[node.ascendancyName])
				if prefix and asset(prefix .. name) then name = prefix .. name end
			end
			result[state] = asset(name)
		end
		return result
	end

	local function artOf(node)
		local art = asObject()
		if node.type == "ClassStart" then
			art.frame = asObject({ unalloc = asset("PSStartNodeBackgroundInactive"), alloc = asset(node.startArt) })
		elseif node.type == "AscendClassStart" then
			local name = "AscendancyMiddle"
			local prefix = node.ascendancyName and tree.bloodlineSpritePrefixes and tree.bloodlineSpritePrefixes[node.ascendancyName]
			if prefix and asset(prefix .. name) then name = prefix .. name end
			art.frame = asObject({ unalloc = asset(name), alloc = asset(name) })
		elseif node.type == "Socket" then
			-- The socket's frame is its picture; a socketed jewel's art goes on top (tree.state).
			local alt = node.expansionJewel and "Alt" or ""
			local prefix = node.name == "Charm Socket" and "Azmeri" or ""
			art.frame = asObject({
				unalloc = asset(prefix .. (node.overlay["unalloc" .. alt] or "")),
				path = asset(prefix .. (node.overlay["path" .. alt] or "")),
				alloc = asset(prefix .. (node.overlay["alloc" .. alt] or "")),
			})
		elseif node.type == "Mastery" then
			local ms = node.masterySprites
			if node.masteryEffects and ms then
				art.icon = asObject({
					unalloc = sprite(ms.inactiveIcon and ms.inactiveIcon.masteryInactive),
					alloc = sprite(ms.activeIcon and ms.activeIcon.masteryActiveSelected),
				})
				art.effect = sprite(ms.activeEffectImage and ms.activeEffectImage.masteryActiveEffect)
			else
				local icon = sprite(node.sprites and node.sprites.mastery)
				art.icon = asObject({ unalloc = icon, alloc = icon })
			end
		elseif node.sprites then
			local t = node.type:lower()
			art.icon = asObject({ unalloc = sprite(node.sprites[t .. "Inactive"]), alloc = sprite(node.sprites[t .. "Active"]) })
			art.frame = frames(node)
			if node.isTattoo and node.effectSprites then art.effect = sprite(node.effectSprites.tattooActiveEffect) end
		end
		return art
	end

	local nodes = asObject()
	for id, node in pairs(tree.nodes) do
		if isDrawable(node) then
			nodes[tostring(id)] = artOf(node)
		end
	end
	-- Cluster jewel passives are made per build (PassiveSpec:BuildSubgraph) from the notables and
	-- keystones in the tree data and the small passives in data.clusterJewels: load all their
	-- pictures now, so tree.state can give each build's cluster passives their art.
	local spriteTypes = { "normalActive", "normalInactive", "notableActive", "notableInactive",
		"keystoneActive", "keystoneInactive", "mastery" }
	local function loadIcon(icon)
		local entries = icon and tree.spriteMap[icon]
		if entries then
			for _, spriteType in ipairs(spriteTypes) do sprite(entries[spriteType]) end
		end
	end
	for _, node in pairs(tree.clusterNodeMap or { }) do loadIcon(node.icon) end
	for _, node in pairs(tree.keystoneMap or { }) do loadIcon(node.icon) end
	for _, jewel in pairs(data.clusterJewels and data.clusterJewels.jewels or { }) do
		for _, skill in pairs(jewel.skills or { }) do
			loadIcon(skill.icon)
			loadIcon(skill.masteryIcon)
		end
	end
	loadIcon("Art/2DArt/SkillIcons/passives/MasteryBlank.png")
	for _, state in ipairs({ "unalloc", "path", "alloc" }) do
		for _, overlay in pairs(tree.nodeOverlay or { }) do asset(overlay[state]) end
		for _, alt in ipairs({ "", "Alt" }) do
			local socket = tree.nodeOverlay and tree.nodeOverlay.Socket
			if socket then asset(socket[state .. alt]) end
		end
	end

	local groups = { }
	for _, group in pairs(tree.groups) do
		if not group.isProxy then
			local entry
			if group.ascendancyName then
				if group.isAscendancyStart then
					entry = { x = group.x, y = group.y, image = asset("Classes" .. group.ascendancyName), ascendancy = group.ascendancyName }
				end
			elseif group.oo and group.oo[3] then
				entry = { x = group.x, y = group.y, image = asset("PSGroupBackground3"), half = true }
			elseif group.oo and group.oo[2] then
				entry = { x = group.x, y = group.y, image = asset("PSGroupBackground2") }
			elseif group.oo and group.oo[1] then
				entry = { x = group.x, y = group.y, image = asset("PSGroupBackground1") }
			end
			if entry and entry.image then groups[#groups + 1] = entry end
		end
	end

	-- PoB places each class's background art by hand (the tree data has no position for it).
	local classArt = asObject()
	for classId, place in pairs({
		[1] = { -2750, 1600, "BackgroundStr" }, [2] = { 2550, 1600, "BackgroundDex" }, [3] = { -250, -2200, "BackgroundInt" },
		[4] = { -150, 2350, "BackgroundStrDex" }, [5] = { -2100, -1500, "BackgroundStrInt" }, [6] = { 2350, -1950, "BackgroundDexInt" },
	}) do
		local key = asset(place[3])
		if key then classArt[tostring(classId)] = { x = place[1], y = place[2], image = key } end
	end

	-- Every jewel picture, so socketed jewels (sent with the tree state) can be drawn.
	for name in pairs(tree.assets) do
		if name:match("^JewelSocketActive") or name:match("^CharmSocketActive") then asset(name) end
	end

	return { treeVersion = tree.treeVersion, images = images, nodes = nodes, groups = groups, classArt = classArt }, artOf
end

-- Each tree's art (worked out once), and its artOf for cluster passives.
local artCache = setmetatable({ }, { __mode = "k" })
local function treeArtFor(tree)
	if not artCache[tree] then
		local result, artOf = treeArt(tree)
		artCache[tree] = { result = result, artOf = artOf }
	end
	return artCache[tree]
end

methods["tree.art"] = function()
	return treeArtFor(currentBuild().spec.tree).result
end

local function stripColours(text)
	return (text:gsub("%^x%x%x%x%x%x%x", ""):gsub("%^%d", ""))
end

-- ---- Affix identification ---------------------------------------------------
-- PoB keeps prefix/suffix and tier details only for items crafted in PoB or
-- copied in game with Ctrl+Alt+C, so ExileBuilder works them out from PoB's own mod
-- database: each explicit line is matched against the affixes that can roll on
-- the item's base, and the tier is the mod's rank (by mod level) among the
-- same mod's versions that can roll on that base. Tier 1 is the best.

local NUMBER = "%-?%d+%.?%d*"
local RANGE = "%((%-?%d+%.?%d*)%-(%-?%d+%.?%d*)%)"

-- The line with every number and (min-max) range replaced by #.
local function modTemplate(text)
	return (text:gsub("%-?" .. RANGE, "#"):gsub(NUMBER, "#"))
end

-- Each number or (min-max) range in the line, in order, as { min, max }.
local function modRanges(text)
	local list, pos = { }, 1
	while true do
		local rs, re, a, b = text:find(RANGE, pos)
		local ns, ne, n = text:find("(" .. NUMBER .. ")", pos)
		if not ns then break end
		if rs and rs <= ns then
			a, b = tonumber(a), tonumber(b)
			if rs > 1 and text:sub(rs - 1, rs - 1) == "-" then a, b = -a, -b end -- "-(9-7)"
			if a > b then a, b = b, a end
			list[#list + 1] = { a, b }
			pos = re + 1
		else
			n = tonumber(n)
			list[#list + 1] = { n, n }
			pos = ne + 1
		end
	end
	return list
end

local function fits(values, ranges)
	if #values ~= #ranges then return false end
	for i, v in ipairs(values) do
		local r = ranges[i]
		if v[1] < r[1] - 1e-6 or v[1] > r[2] + 1e-6 then return false end
	end
	return true
end

-- template -> list of { id, mod, line } for an affix table, built once per table.
local affixIndexCache = setmetatable({ }, { __mode = "k" })
local function affixIndex(affixes)
	local index = affixIndexCache[affixes]
	if index then return index end
	index = { }
	for id, mod in pairs(affixes) do
		if type(mod) == "table" and (mod.type == "Prefix" or mod.type == "Suffix") then
			for i, line in ipairs(mod) do
				local key = modTemplate(line)
				index[key] = index[key] or { }
				table.insert(index[key], { id = id, mod = mod, line = i })
			end
		end
	end
	affixIndexCache[affixes] = index
	return index
end

local masterIndex
local function craftedIndex()
	if not masterIndex then
		masterIndex = { }
		for id, mod in ipairs(data.masterMods or { }) do
			for i, line in ipairs(mod) do
				local key = modTemplate(line)
				masterIndex[key] = masterIndex[key] or { }
				table.insert(masterIndex[key], { id = id, mod = mod, line = i })
			end
		end
	end
	return masterIndex
end

local function canRoll(item, mod)
	local ok, result = pcall(item.CanHaveMod, item, mod)
	return ok and result
end

-- Tier of mod among the versions of the same mod (same group, type and lines)
-- that can roll on this item, ranked by mod level, highest first.
local function tierOf(item, chosen)
	local family = { }
	local key = chosen.type .. "|" .. tostring(chosen.group)
	for _, line in ipairs(chosen) do key = key .. "|" .. modTemplate(line) end
	for _, mod in pairs(item.affixes) do
		if type(mod) == "table" and mod.type == chosen.type and mod.group == chosen.group and #mod == #chosen then
			local k = mod.type .. "|" .. tostring(mod.group)
			for _, line in ipairs(mod) do k = k .. "|" .. modTemplate(line) end
			if k == key and canRoll(item, mod) then family[#family + 1] = mod end
		end
	end
	table.sort(family, function(a, b) return (a.level or 0) > (b.level or 0) end)
	for i, mod in ipairs(family) do
		if mod == chosen then return i, #family end
	end
end

local function rangeTexts(text)
	local list = { }
	for a, b in text:gmatch(RANGE) do
		a, b = tonumber(a), tonumber(b)
		if a > b then a, b = b, a end
		list[#list + 1] = (a == b) and tostring(a) or (tostring(a) .. "\226\128\147" .. tostring(b)) -- en dash
	end
	return list
end

-- Affix details for every explicit line of a rare or magic item, keyed by modLine.
local function identifyAffixes(item, lines)
	local result = { }
	local counts = { Prefix = 0, Suffix = 0, unknown = 0 }
	if not (item.affixes and (item.rarity == "RARE" or item.rarity == "MAGIC")) then return result end
	result.counts = counts
	local index = affixIndex(item.affixes)
	local entries = { }
	for _, modLine in ipairs(lines) do
		local text = item:CheckModLineVariant(modLine) and itemLib.formatModLine(modLine)
		if text then
			text = stripColours(text)
			entries[#entries + 1] = { modLine = modLine, key = modTemplate(text), values = modRanges(text) }
		end
	end
	local byKey = { }
	for _, e in ipairs(entries) do byKey[e.key] = byKey[e.key] or e end
	local used = { }
	for _, e in ipairs(entries) do
		if not used[e] then
			local modLine = e.modLine
			if modLine.crafted then
				local best
				for _, c in ipairs(craftedIndex()[e.key] or { }) do
					if fits(e.values, modRanges(c.mod[c.line])) and (not c.mod.types or c.mod.types[item.type]) then best = c break end
				end
				if best then counts[best.mod.type] = counts[best.mod.type] + 1 else counts.unknown = counts.unknown + 1 end
				result[modLine] = { type = best and best.mod.type or nil, crafted = true,
					name = best and best.mod.affix or nil, range = best and rangeTexts(best.mod[best.line]) or nil }
			else
				-- Prefer, in order: a one-line mod that can roll here, a hybrid that can
				-- roll here whose other lines are also on the item, then any matching mod
				-- (essence, influence and other special mods can't roll naturally).
				local best, bestScore, partners
				for _, c in ipairs(index[e.key] or { }) do
					if fits(e.values, modRanges(c.mod[c.line])) then
						local others, ok = { }, true
						for i, line in ipairs(c.mod) do
							if i ~= c.line then
								local other = byKey[modTemplate(line)]
								if other and not used[other] and fits(other.values, modRanges(line)) then
									others[#others + 1] = other
								else
									ok = false
								end
							end
						end
						if ok then
							local rollable = canRoll(item, c.mod)
							local score = (rollable and 4 or 0) + (#c.mod == 1 and 2 or 1)
							if item.itemLevel and c.mod.level and c.mod.level > item.itemLevel then score = score - 3 end
							if not bestScore or score > bestScore then best, bestScore, partners = c, score, others end
						end
					end
				end
				if best then
					local tier, tiers = tierOf(item, best.mod)
					local info = { type = best.mod.type, name = best.mod.affix, tier = tier, tiers = tiers,
						range = rangeTexts(best.mod[best.line]), hybrid = #best.mod > 1 or nil }
					result[modLine] = info
					counts[info.type] = counts[info.type] + 1
					for _, other in ipairs(partners) do
						used[other] = true
						local i
						for j, line in ipairs(best.mod) do if modTemplate(line) == other.key then i = j end end
						result[other.modLine] = { type = info.type, name = info.name, tier = tier, tiers = tiers,
							range = rangeTexts(best.mod[i]), hybrid = true }
					end
				else
					-- Recognised as a prefix or suffix but no single tier fits the value
					-- (for example two mods adding to the same stat).
					local kinds = { }
					for _, c in ipairs(index[e.key] or { }) do kinds[c.mod.type] = true end
					if kinds.Prefix and not kinds.Suffix then result[modLine] = { type = "Prefix" }
					elseif kinds.Suffix and not kinds.Prefix then result[modLine] = { type = "Suffix" } end
					-- Its count is unknown: it may be one mod or two adding together.
					counts.unknown = counts.unknown + 1
				end
			end
			used[e] = true
		end
	end
	return result
end

-- An item's mod lines of one section, as PoB shows them (ranges applied,
-- other variants' lines left out), each tagged with what kind of mod it is.
local function modLines(item, lines, section, affixInfo)
	local result = { }
	for _, modLine in ipairs(lines or { }) do
		if item:CheckModLineVariant(modLine) then
			local text = itemLib.formatModLine(modLine)
			if text then
				local kind = section
				if modLine.fractured then kind = "fractured"
				elseif modLine.crafted then kind = "crafted"
				elseif modLine.mutated then kind = "mutated"
				elseif modLine.crucible then kind = "crucible"
				elseif modLine.custom then kind = "custom" end
				local affix = affixInfo and affixInfo[modLine]
				-- A unique's (or PoB-crafted item's) roll range, from PoB's own line.
				local range = affix and affix.range or (modLine.line:find(RANGE) and rangeTexts(modLine.line)) or nil
				result[#result + 1] = {
					text = stripColours(text),
					kind = kind,
					unsupported = modLine.extra and true or nil,
					affix = affix and affix.type or nil,
					affixName = affix and affix.name or nil,
					tier = affix and affix.tier or nil,
					tiers = affix and affix.tiers or nil,
					hybrid = affix and affix.hybrid or nil,
					range = (range and #range > 0) and range or nil,
				}
			end
		end
	end
	return result
end

-- How many prefixes and suffixes the item may have, by PoB's rules
-- (Item:ParseRaw), including "+1 Prefix Modifier allowed" lines.
local function affixLimits(item)
	local each
	if item.rarity == "MAGIC" then
		each = 1
	elseif item.rarity == "RARE" then
		each = (((item.type == "Jewel" and not (item.base and item.base.subType == "Abyss" and item.corrupted)) or item.type == "Graft") and 2 or 3)
	else
		return nil
	end
	local prefixes = math.max(math.min(((item.prefixes and item.prefixes.limit) or 0) + each, each * 2), 0)
	local suffixes = math.max(math.min(((item.suffixes and item.suffixes.limit) or 0) + each, each * 2), 0)
	return prefixes, suffixes
end

local function describeItem(item)
	local influences = { }
	for _, info in ipairs(itemLib.influenceInfo and itemLib.influenceInfo.all or { }) do -- none in PoE2
		if item[info.key] then
			influences[#influences + 1] = info.display
		end
	end
	local affixInfo = identifyAffixes(item, item.explicitModLines or { })
	-- A crafted item knows its affixes exactly (hybrid mods are one affix with two lines).
	if item.crafted and affixInfo.counts and item.prefixes and item.suffixes then
		local function chosen(list)
			local n = 0
			for _, affix in ipairs(list) do
				if affix.modId and affix.modId ~= "None" then n = n + 1 end
			end
			return n
		end
		affixInfo.counts.Prefix = chosen(item.prefixes)
		affixInfo.counts.Suffix = chosen(item.suffixes)
		affixInfo.counts.unknown = 0
	end
	local prefixLimit, suffixLimit = affixLimits(item)
	local sockets = { }
	for i, socket in ipairs(item.sockets or { }) do
		sockets[#sockets + 1] = { color = socket.color, group = socket.group }
	end
	-- Armour pieces and shields: their defence type from the base (as the game's
	-- base groups: Armour, Evasion, Energy Shield, hybrids, Ward), and the item's
	-- defences with quality and mods (PoB's armourData).
	local defence
	local baseArmour = item.base and item.base.armour
	if baseArmour then
		local kinds, short = { }, { }
		for _, k in ipairs({ { "ArmourBaseMin", "Armour", "AR" }, { "EvasionBaseMin", "Evasion", "EV" }, { "EnergyShieldBaseMin", "Energy Shield", "ES" }, { "WardBaseMin", "Ward", "WD" } }) do
			if (baseArmour[k[1]] or 0) > 0 then
				kinds[#kinds + 1] = k[2]
				short[#short + 1] = k[3]
			end
		end
		local data = item.armourData or { }
		if #kinds > 0 then
			defence = {
				type = table.concat(kinds, "/"),
				short = table.concat(short, "/"),
				armour = (data.Armour or 0) > 0 and data.Armour or nil,
				evasion = (data.Evasion or 0) > 0 and data.Evasion or nil,
				energyShield = (data.EnergyShield or 0) > 0 and data.EnergyShield or nil,
				ward = (data.Ward or 0) > 0 and data.Ward or nil,
				block = (data.BlockChance or 0) > 0 and data.BlockChance or nil,
			}
		end
	end
	return {
		defence = defence,
		id = item.id,
		name = item.title or item.name,
		base = item.baseName,
		rarity = item.rarity,
		type = item.type,
		quality = item.quality,
		levelRequirement = item.requirements and item.requirements.level,
		corrupted = item.corrupted or nil,
		mirrored = item.mirrored or nil,
		influences = influences,
		sockets = sockets,
		enchants = modLines(item, item.enchantModLines, "enchant"),
		scourge = modLines(item, item.scourgeModLines, "scourge"),
		implicits = modLines(item, item.implicitModLines, "implicit"),
		explicits = modLines(item, item.explicitModLines, "explicit", affixInfo),
		itemLevel = item.itemLevel,
		affixes = affixInfo.counts and {
			prefixes = affixInfo.counts.Prefix,
			suffixes = affixInfo.counts.Suffix,
			unknown = affixInfo.counts.unknown,
			prefixLimit = prefixLimit,
			suffixLimit = suffixLimit,
		} or nil,
		crucible = modLines(item, item.crucibleModLines, "crucible"),
		raw = item:BuildRaw(),
	}
end

-- The build's equipped items, slot by slot in PoB's order. Jewels are listed
-- only for sockets the build has allocated.
methods["build.items"] = function()
	local build = currentBuild()
	local itemsTab = build.itemsTab
	local slots = { }
	for _, slot in ipairs(itemsTab.orderedSlots) do
		local itemId = slot.selItemId
		local item = itemId and itemId ~= 0 and itemsTab.items[itemId]
		local socketAllocated = not slot.nodeId or build.spec.allocNodes[slot.nodeId]
		if item and socketAllocated then
			slots[#slots + 1] = {
				slot = slot.slotName,
				label = slot.label,
				weaponSwap = slot.weaponSet == 2 or nil,
				jewelNodeId = slot.nodeId,
				item = describeItem(item),
			}
		end
	end
	-- Items saved in the build that no slot holds (an imported character's own item, say, when the
	-- build author equipped a different one), with the gear slots each would fit.
	local inUse = { }
	for _, slot in pairs(itemsTab.slots) do
		if slot.selItemId and slot.selItemId ~= 0 then inUse[slot.selItemId] = true end
	end
	local spare = { }
	for _, itemId in ipairs(itemsTab.itemOrderList) do
		local item = itemsTab.items[itemId]
		if item and not inUse[itemId] then
			local fits = { }
			for _, slot in ipairs(itemsTab.orderedSlots) do
				if not slot.nodeId and itemsTab:IsItemValidForSlot(item, slot.slotName) then
					fits[#fits + 1] = slot.slotName
				end
			end
			spare[#spare + 1] = { fits = fits, item = describeItem(item) }
		end
	end
	return { slots = slots, spare = spare, useSecondWeaponSet = itemsTab.activeItemSet and itemsTab.activeItemSet.useSecondWeaponSet or nil }
end

-- The build's socket groups and gems, and which group is the main skill.
methods["build.skills"] = function()
	local build = currentBuild()
	local groups = { }
	for index, group in ipairs(build.skillsTab.socketGroupList) do
		local gems = { }
		for _, gem in ipairs(group.gemList or { }) do
			local grantedEffect = gem.gemData and gem.gemData.grantedEffect or gem.grantedEffect
			gems[#gems + 1] = {
				name = (gem.gemData and gem.gemData.name) or (grantedEffect and grantedEffect.name) or gem.nameSpec,
				level = gem.level,
				quality = gem.quality,
				enabled = gem.enabled and true or false,
				support = grantedEffect and grantedEffect.support and true or false,
				color = grantedEffect and grantedEffect.color,
				error = gem.errMsg,
				maxLevel = gem.gemData and #gem.gemData.grantedEffect.levels or nil,
			}
		end
		local activeSkills = { }
		for _, activeSkill in ipairs(group.displaySkillList or { }) do
			local effect = activeSkill.activeEffect and activeSkill.activeEffect.grantedEffect
			activeSkills[#activeSkills + 1] = effect and effect.name or "?"
		end
		-- The item the group is socketed in, and its sockets ("R-R-G B" style: dashes link).
		local slotItem, slotSockets
		local itemSlot = group.slot and build.itemsTab.slots[group.slot]
		local item = itemSlot and build.itemsTab.items[itemSlot.selItemId]
		if item then
			slotItem = item.title or item.name
			local parts, last = { }, nil
			for _, socket in ipairs(item.sockets or { }) do
				if last then parts[#parts + 1] = socket.group == last and "-" or " " end
				parts[#parts + 1] = socket.color
				last = socket.group
			end
			slotSockets = #parts > 0 and table.concat(parts) or nil
		end
		-- Which of the group's skills is shown (PoB's "Main skill" dropdown, e.g. Blight or Vaal
		-- Blight), and that skill's parts and stages (e.g. Blight's "Maximum Sustainable Stacks").
		local selected = group.mainActiveSkill or 1
		local parts, part, stages
		local shown = group.displaySkillList and group.displaySkillList[selected]
		local effect = shown and shown.activeEffect
		if effect and effect.grantedEffect then
			local srcInstance = effect.srcInstance or { }
			local granted = effect.grantedEffect
			if granted.parts and #granted.parts > 1 then
				parts = { }
				for i, p in ipairs(granted.parts) do parts[i] = p.name end
				part = srcInstance.skillPart or 1
				local partData = granted.parts[part]
				if partData and partData.stages then
					stages = srcInstance.skillStageCount or (shown.skillData and shown.skillData.stagesMax) or partData.stagesMin or 1
				end
			elseif skillFlagsOf(shown).multiStage then
				stages = srcInstance.skillStageCount or (shown.skillData and (shown.skillData.stagesMax or shown.skillData.stagesMin)) or 1
			end
		end
		groups[#groups + 1] = {
			index = index,
			label = group.displayLabel or group.label,
			mainActiveSkill = selected,
			parts = parts,
			part = part,
			stages = stages,
			slot = group.slot,
			slotItem = slotItem,
			slotSockets = slotSockets,
			source = group.source,
			enabled = group.enabled and true or false,
			includeInFullDps = group.includeInFullDPS and true or false,
			isMain = build.mainSocketGroup == index,
			activeSkills = activeSkills,
			gems = gems,
		}
	end
	local tab = build.skillsTab
	return {
		mainGroup = build.mainSocketGroup,
		groups = groups,
		canUndo = tab.undo and tab.undo[2] ~= nil or false,
		canRedo = tab.redo and tab.redo[1] ~= nil or false,
	}
end

-- Makes a socket group the main skill, the way PoB's "Main skill" dropdown does.
methods["build.setMainSkill"] = function(params)
	local build = currentBuild()
	local index = assert(tonumber(params.group), "params.group is required")
	local group = build.skillsTab.socketGroupList[index]
	assert(group, "No socket group " .. index)
	build.mainSocketGroup = index
	-- Optional: which of the group's skills to show, its part, and its stage count (as PoB's
	-- main skill, skill part and "Stages:" controls).
	if params.skill then group.mainActiveSkill = tonumber(params.skill) end
	if params.part or params.stages then
		runCallback("OnFrame")
		local shown = group.displaySkillList and group.displaySkillList[group.mainActiveSkill or 1]
		local srcInstance = shown and shown.activeEffect and shown.activeEffect.srcInstance
		if srcInstance then
			if params.part then srcInstance.skillPart = tonumber(params.part) end
			if params.stages then srcInstance.skillStageCount = tonumber(params.stages) end
		end
		build.buildFlag = true
	end
	build.modFlag = true
	build.buildFlag = true
	runCallback("OnFrame")
	return summary(build)
end

-- How PoB arrives at one sidebar stat: the same sections PoB's breakdown popup
-- shows (calculation lines and modifier tables), built by PoB's own
-- CalcBreakdownControl and returned as plain text.
local function findDisplayStat(build, statId, actorName)
	local env = build.calcsTab.mainEnv
	local actor = actorName == "minion" and env.minion or env.player
	local list = actorName == "minion" and build.minionDisplayStats or build.displayStats
	if not actor then return nil end
	for _, statData in ipairs(list) do
		local id = statData.stat and (statData.stat .. (statData.childStat and ("." .. statData.childStat) or ""))
		if id == statId and matchFlags(statData.flag, statData.notFlag, skillFlagsOf(actor.mainSkill)) then
			return statData
		end
	end
end

-- PoB adds thousands separators when it draws breakdown text; do the same.
local function withSeparators(text)
	local ok, result = pcall(formatNumSep, text)
	return ok and type(result) == "string" and result or text
end

local function cellText(value)
	if type(value) == "number" then
		return withSeparators(tostring(cleanNumber(value)))
	elseif type(value) == "string" then
		return withSeparators(stripColours(value))
	end
	return nil
end

local function captureBreakdown(control)
	local sections = { }
	for _, section in ipairs(control.sectionList or { }) do
		if section.type == "TEXT" then
			local lines = { }
			for _, line in ipairs(section.lines) do
				lines[#lines + 1] = withSeparators(stripColours(tostring(line)))
			end
			sections[#sections + 1] = { type = "text", lines = lines }
		elseif section.type == "TABLE" then
			-- Keep only columns that have something in them.
			local columns, keys = { }, { }
			for _, col in ipairs(section.colList) do
				for _, row in ipairs(section.rowList) do
					if cellText(row[col.key]) and cellText(row[col.key]) ~= "" then
						columns[#columns + 1] = { label = col.label, right = col.right and true or nil }
						keys[#keys + 1] = col.key
						break
					end
				end
			end
			local rows = { }
			for _, row in ipairs(section.rowList) do
				local cells = { }
				for i, k in ipairs(keys) do
					cells[i] = cellText(row[k]) or ""
				end
				rows[#rows + 1] = cells
			end
			sections[#sections + 1] = {
				type = "table",
				label = section.label and stripColours(section.label) or nil,
				footer = section.footer and stripColours(section.footer) or nil,
				columns = columns,
				rows = rows,
			}
		end
	end
	return sections
end

methods["build.breakdown"] = function(params)
	local build = currentBuild()
	local actorName = params.actor == "minion" and "minion" or "player"
	local statData = assert(findDisplayStat(build, params.stat, actorName), "Unknown stat " .. tostring(params.stat))
	local key = build:GetStatBreakdownKey(statData, actorName)
	if not key then
		return { label = statData.label, sections = { } }
	end
	local ignored
	if statData.ignoredSections then
		ignored = { }
		for _, label in ipairs(statData.ignoredSections) do ignored[label] = true end
	end
	local displayData = build:GetSidebarBreakdown(key, statData.modNames, ignored, actorName)
	local control = build.controls.breakdown
	control.clearDisplayFunc = function() end
	control.sourceData = nil
	control:SetBreakdownData(displayData, false, actorName)

	local sections = captureBreakdown(control)
	control.sourceData = nil
	return { label = statData.label, sections = sections }
end

-- ---- Tree editing ----------------------------------------------------------
-- Uses the same PassiveSpec calls as PoB's tree view: AllocNode (with PoB's
-- shortest path), DeallocNode (with everything that depends on the node),
-- mastery effect selection and the spec's undo/redo history.

-- An error meant for the user (shown as-is, without a Lua stack trace).
-- Runs PoB's frame to recalculate after a change. In Auto level mode PoB
-- re-estimates the character level from the points used only after it has
-- calculated, so the numbers would lag one change behind (PoB shows them once
-- something else changes, or when the build is reopened). Recalculate once
-- more when that happens, so ExileBuilder always shows the settled numbers.
local function recalculate(build)
	local level = build.characterLevel
	runCallback("OnFrame")
	if build.characterLevel ~= level then
		build.buildFlag = true
		runCallback("OnFrame")
	end
end

local function userError(message)
	error({ user = message }, 0)
end

local function specNode(spec, nodeId)
	local node = spec.nodes[tonumber(nodeId)]
	assert(node, "Unknown passive node " .. tostring(nodeId))
	return node
end

local function pointsInfo(build)
	local spec = build.spec
	local used, ascUsed = spec:CountAllocNodes()
	local extra = build.calcsTab.mainOutput and build.calcsTab.mainOutput.ExtraPoints or 0
	return {
		used = used,
		max = 99 + 23 + extra,
		ascendancyUsed = ascUsed,
		ascendancyMax = 8,
		canUndo = spec.undo[2] ~= nil,
		canRedo = spec.redo[1] ~= nil,
	}
end

local function treeStateOf(build)
	local spec = build.spec
	local allocated = { }
	for id in pairs(spec.allocNodes) do
		local node = spec.nodes[id] or spec.tree.nodes[id]
		allocated[#allocated + 1] = { id = id, name = node and node.dn, stats = node and node.sd }
	end
	-- The picture of each socketed jewel, as PoB's tree view draws it.
	local jewels = asObject()
	local viewer = build.treeTab and build.treeTab.viewer
	if viewer and build.itemsTab then
		for id, node in pairs(spec.allocNodes) do
			if node.type == "Socket" then
				local ok, _, jewel = pcall(build.itemsTab.GetSocketAndJewelForNodeID, build.itemsTab, id)
				if ok and jewel then
					local alt = node.expansionJewel and not (jewel.base and jewel.base.subType == "Blightcore")
					local name = viewer:GetJewelSocketOverlay(jewel, alt)
					if name then jewels[tostring(id)] = "asset:" .. name end
				end
			end
		end
	end
	-- Each socketed jewel's radius (as PassiveTreeView's drawJewelRadius), and the
	-- standard radii for an empty socket.
	local jewelRadii = asObject()
	local socketJewels = asObject()
	if build.itemsTab then
		for id, node in pairs(spec.nodes) do
			if node.type == "Socket" then
				local ok, _, jewel = pcall(build.itemsTab.GetSocketAndJewelForNodeID, build.itemsTab, id)
				if ok and jewel then
					-- What's socketed, for the socket's tooltip: name, base and its lines
					-- (for cluster jewels: what the passives grant, and the notables).
					local lines = { }
					for _, list in ipairs({ jewel.enchantModLines or { }, jewel.implicitModLines or { }, jewel.explicitModLines or { } }) do
						for _, modLine in ipairs(list) do
							local text = jewel:CheckModLineVariant(modLine) and itemLib.formatModLine(modLine)
							if text then lines[#lines + 1] = stripColours(text) end
						end
					end
					socketJewels[tostring(id)] = {
						name = jewel.title or jewel.name,
						base = jewel.baseName,
						rarity = jewel.rarity,
						cluster = jewel.clusterJewel and true or nil,
						lines = lines,
					}
				end
				local radius = ok and jewel and jewel.jewelRadiusIndex and data.jewelRadius[jewel.jewelRadiusIndex]
				if radius and not (jewel.base and jewel.base.subType == "Abyss") then
					jewelRadii[tostring(id)] = { outer = radius.outer, inner = radius.inner, label = radius.label, jewel = jewel.title or jewel.name }
				end
			end
		end
	end
	local radii = { }
	for _, radius in ipairs(data.jewelRadius or { }) do
		if radius.inner == 0 then radii[#radii + 1] = { outer = radius.outer, inner = 0, label = radius.label } end
	end
	-- Cluster jewel passives: PoB builds them as subgraphs of the socket's jewel.
	local clusterNodes, clusterLinks, seen = { }, { }, { }
	local tree = spec.tree
	for _, subGraph in pairs(spec.subGraphs or { }) do
		for _, node in ipairs(subGraph.nodes or { }) do
			if node.x and node.y then
				clusterNodes[#clusterNodes + 1] = {
					id = node.id, x = node.x, y = node.y, type = node.type, name = node.dn, stats = node.sd, orbit = node.o,
				}
				for _, other in ipairs(node.linked or { }) do
					local a, b = math.min(node.id, other.id), math.max(node.id, other.id)
					local key = a .. ":" .. b
					if not seen[key] and other.x and other.y and other.type ~= "Mastery" and node.type ~= "Mastery" then
						seen[key] = true
						local link = { a = node.id, b = other.id }
						if node.group == other.group and node.o == other.o and (node.o or 0) > 0 and node.angle and other.angle and node.group.x then
							local a1, a2 = node.angle, other.angle
							if a1 > a2 then a1, a2 = a2, a1 end
							local sweep = a2 - a1
							if sweep >= math.pi then a1, sweep = a2, math.pi * 2 - sweep end
							link.arc = { cx = node.group.x, cy = node.group.y, r = tree.orbitRadii[node.o + 1], start = a1, sweep = sweep }
						end
						clusterLinks[#clusterLinks + 1] = link
					end
				end
			end
		end
	end
	-- Pictures for the cluster passives (their keys are all in tree.art).
	local clusterArt = asObject()
	if #clusterNodes > 0 then
		local artOf = treeArtFor(tree).artOf
		for _, subGraph in pairs(spec.subGraphs or { }) do
			for _, node in ipairs(subGraph.nodes or { }) do
				if node.x and node.y then
					local ok, art = pcall(artOf, node)
					if ok then clusterArt[tostring(node.id)] = art end
				end
			end
		end
	end
	return {
		treeVersion = spec.treeVersion,
		className = spec.curClassName,
		clusterArt = clusterArt,
		ascendancy = spec.curAscendClassName,
		allocated = allocated,
		jewels = jewels,
		jewelRadii = jewelRadii,
		socketJewels = socketJewels,
		radii = radii,
		clusterNodes = clusterNodes,
		clusterLinks = clusterLinks,
		-- Internal ascendancy ids (as on tree nodes and art): the ascendancy and any Bloodline.
		ascendancyIds = { spec.curAscendClassBaseName, spec.curSecondaryAscendClass and spec.curSecondaryAscendClass.id or nil },
		points = pointsInfo(build),
	}
end

methods["tree.state"] = function()
	return treeStateOf(currentBuild())
end

local function afterTreeChange(build)
	build.spec:AddUndoState()
	build.buildFlag = true
	recalculate(build)
	return { summary = summary(build), tree = treeStateOf(build) }
end

-- The mastery effects a mastery node can take (not already used by another mastery).
local function masteryOptions(spec, node)
	if node.type ~= "Mastery" or not node.masteryEffects then
		return nil
	end
	local options = { }
	for _, effect in pairs(node.masteryEffects) do
		local assignedNodeId = isValueInTable(spec.masterySelections, effect.effect)
		if not assignedNodeId or assignedNodeId == node.id then
			options[#options + 1] = { id = effect.effect, text = table.concat(effect.stats, " / ") }
		end
	end
	return options
end

-- What clicking a node would do: the path PoB would take, and the stat changes
-- PoB's tooltip would show (from PoB's own AddStatComparesToTooltip).
methods["tree.preview"] = function(params)
	local build = currentBuild()
	local spec = build.spec
	local node = specNode(spec, params.node)
	local isGranted = build.calcsTab.mainEnv.grantedPassives[node.id]
	local path = (node.alloc and node.depends) or node.path or { }
	local pathIds = { }
	for _, pathNode in ipairs(path) do
		pathIds[#pathIds + 1] = pathNode.id
	end

	local lines = { }
	local tooltip = {
		AddLine = function(_, _, text)
			local tone = "note"
			if text:find(colorCodes.POSITIVE, 1, true) then tone = "positive"
			elseif text:find(colorCodes.NEGATIVE, 1, true) then tone = "negative"
			elseif text:match("give you") or text:match("^%^7Minion:") or text:match("^%^7Player:") then tone = "header" end
			lines[#lines + 1] = { text = stripColours(text), tone = tone }
		end,
		AddSeparator = function() end,
	}

	local isMasteryChoice = node.type == "Mastery" and node.allMasteryOptions and not node.alloc
	if not isMasteryChoice and (node.path or node.alloc or isGranted) then
		local calcFunc, calcBase = build.calcsTab:GetMiscCalculator(build)
		local pathNodes = { }
		for _, pathNode in ipairs(path) do pathNodes[pathNode] = true end
		local nodeOutput, pathOutput
		if node.alloc then
			nodeOutput = calcFunc({ removeNodes = { [node] = true } })
			if #path > 1 then pathOutput = calcFunc({ removeNodes = pathNodes }) end
		elseif isGranted then
			nodeOutput = calcFunc({ removeNodes = { [node.id] = true } })
		else
			nodeOutput = calcFunc({ addNodes = { [node] = true } })
			if #path > 1 then pathOutput = calcFunc({ addNodes = pathNodes }) end
		end
		local count = build:AddStatComparesToTooltip(tooltip, calcBase, nodeOutput,
			node.alloc and "^7Unallocating this node will give you:"
			or isGranted and "^7This node is granted by an item. Removing it will give you:"
			or "^7Allocating this node will give you:")
		if pathOutput and not isGranted then
			count = count + build:AddStatComparesToTooltip(tooltip, calcBase, pathOutput,
				node.alloc and "^7Unallocating this node and all nodes depending on it will give you:"
				or "^7Allocating this node and all nodes leading to it will give you:", #path)
		end
		if count == 0 then
			lines[#lines + 1] = { text = node.alloc and "No changes from unallocating this node." or "No changes from allocating this node.", tone = "note" }
		end
	end

	return {
		node = node.id,
		allocated = node.alloc and true or false,
		canAllocate = (node.path ~= nil) and not node.alloc,
		granted = isGranted and true or false,
		path = pathIds,
		pathDistance = node.pathDist,
		masteryOptions = (not node.alloc) and masteryOptions(spec, node) or nil,
		lines = lines,
	}
end

-- Allocates a node (and the path to it) or, if it's allocated, removes it and
-- everything that depends on it. Mastery nodes need params.effect.
methods["tree.toggle"] = function(params)
	local build = currentBuild()
	local spec = build.spec
	local node = specNode(spec, params.node)
	if node.alloc then
		spec:DeallocNode(node)
		return afterTreeChange(build)
	end
	if not node.path then
		userError(node.ascendancyName and node.ascendancyName ~= spec.curAscendClassName
			and ("That node belongs to the " .. node.ascendancyName .. " ascendancy.")
			or "That node can't be reached from your allocated passives.")
	end
	if node.type == "Mastery" and node.masteryEffects then
		local effectId = tonumber(params.effect)
		if not effectId then userError("Choose a mastery effect for this node.") end
		local effect = spec.tree.masteryEffects[effectId]
		if not effect then userError("Unknown mastery effect.") end
		node.sd = effect.sd
		node.allMasteryOptions = false
		spec.tree:ProcessStats(node)
		spec.masterySelections[node.id] = effect.id
	end
	spec:AllocNode(node)
	return afterTreeChange(build)
end

methods["tree.undo"] = function()
	local build = currentBuild()
	build.spec:Undo()
	build.buildFlag = true
	recalculate(build)
	return { summary = summary(build), tree = treeStateOf(build) }
end

methods["tree.redo"] = function()
	local build = currentBuild()
	build.spec:Redo()
	build.buildFlag = true
	recalculate(build)
	return { summary = summary(build), tree = treeStateOf(build) }
end

-- ---- Character: class, ascendancy and level --------------------------------
-- Mirrors PoB's class, ascendancy and level controls at the top of a build.

local function sortedById(list)
	table.sort(list, function(a, b) return a.id < b.id end)
	return list
end

local function characterInfo(build)
	local spec = build.spec
	local classes = { }
	for classId, class in pairs(spec.tree.classes) do
		local ascendancies = { }
		for i = 0, #class.classes do
			local ascendClass = class.classes[i]
			if ascendClass then
				ascendancies[#ascendancies + 1] = { id = i, name = ascendClass.name }
			end
		end
		classes[#classes + 1] = { id = classId, name = class.name, ascendancies = sortedById(ascendancies) }
	end
	local secondary
	if spec.tree.alternate_ascendancies then
		secondary = { { id = 0, name = "None" } }
		for id, ascendClass in pairs(spec.tree.alternate_ascendancies) do
			secondary[#secondary + 1] = { id = id, name = ascendClass.name }
		end
		sortedById(secondary)
	end
	return {
		level = build.characterLevel,
		levelAuto = build.characterLevelAutoMode and true or false,
		classId = spec.curClassId,
		ascendClassId = spec.curAscendClassId or 0,
		secondaryAscendClassId = spec.curSecondaryAscendClassId or 0,
		classes = sortedById(classes),
		secondaryAscendancies = secondary,
	}
end

local function afterCharacterChange(build)
	build.spec:AddUndoState()
	build.spec:SetWindowTitleWithBuildClass()
	build.buildFlag = true
	recalculate(build)
	return { summary = summary(build), tree = treeStateOf(build), character = characterInfo(build) }
end

methods["build.character"] = function()
	return characterInfo(currentBuild())
end

-- params.mode: nil = change only if the tree survives (PoB keeps nodes that
-- connect to the new class's start); "reset" = change anyway, dropping
-- unconnected nodes, as PoB's "Continue"; "connect" = first allocate the
-- shortest path to the new class's start, as PoB's "Connect Path".
methods["build.setClass"] = function(params)
	local build = currentBuild()
	local spec = build.spec
	local classId = tonumber(params.classId)
	local class = classId and spec.tree.classes[classId]
	if not class then userError("Unknown class " .. tostring(params.classId)) end
	if classId == spec.curClassId then
		return { summary = summary(build), tree = treeStateOf(build), character = characterInfo(build) }
	end
	local mode = (params.mode == "reset" or params.mode == "connect") and params.mode or nil
	if mode == nil and spec:CountAllocNodes() > 0 and not spec:IsClassConnected(classId) then
		return { needsChoice = true, className = class.name }
	end
	if mode == "connect" and not spec:ConnectToClass(classId) then
		userError("Couldn't find a path from your tree to the " .. class.name .. " start.")
	end
	spec:SelectClass(classId)
	return afterCharacterChange(build)
end

methods["build.setAscendancy"] = function(params)
	local build = currentBuild()
	local spec = build.spec
	local id = tonumber(params.ascendClassId) or 0
	if params.secondary then
		if not (id == 0 or (spec.tree.alternate_ascendancies and spec.tree.alternate_ascendancies[id])) then
			userError("Unknown ascendancy " .. tostring(params.ascendClassId))
		end
		spec:SelectSecondaryAscendClass(id)
	else
		if not spec.curClass.classes[id] then userError("Unknown ascendancy " .. tostring(params.ascendClassId)) end
		spec:SelectAscendClass(id)
	end
	return afterCharacterChange(build)
end

-- params.level sets a manual level; params.auto = true lets PoB estimate the
-- level from the passive points used, like PoB's Auto/Manual button.
methods["build.setLevel"] = function(params)
	local build = currentBuild()
	if params.auto then
		build.characterLevelAutoMode = true
	else
		local level = tonumber(params.level)
		if not level then userError("Level must be a number") end
		build.characterLevel = math.min(math.max(math.floor(level), 1), 100)
		build.characterLevelAutoMode = false
		build.controls.characterLevel:SetText(build.characterLevel)
	end
	build.controls.levelScalingButton.label = build.characterLevelAutoMode and "Auto" or "Manual"
	build.configTab:BuildModList()
	build.modFlag = true
	build.buildFlag = true
	runCallback("OnFrame")
	-- Auto mode settles the level during the frame; recalculate with it.
	build.buildFlag = true
	runCallback("OnFrame")
	return { summary = summary(build), tree = treeStateOf(build), character = characterInfo(build) }
end

-- ---- Skill editing ---------------------------------------------------------
-- Mirrors what PoB's Skills tab controls do: change the gem instance, run
-- SkillsTab:ProcessSocketGroup, add an undo state and flag a rebuild.

local function skillsTab()
	return currentBuild().skillsTab
end

local function groupAt(index)
	local group = skillsTab().socketGroupList[tonumber(index) or -1]
	if not group then userError("That socket group no longer exists.") end
	return group
end

local function editableGroup(index)
	local group = groupAt(index)
	if group.source then userError("This skill is granted by an item and can't be edited.") end
	return group
end

local function afterSkillChange(group)
	local tab = skillsTab()
	if group then tab:ProcessSocketGroup(group) end
	tab:AddUndoState()
	local build = currentBuild()
	build.modFlag = true
	build.buildFlag = true
	runCallback("OnFrame")
	return { summary = summary(build), skills = methods["build.skills"]() }
end

-- Every gem PoB knows, for the "add gem" search.
methods["skills.gemList"] = function()
	local gems = { }
	for id, gem in pairs(currentBuild().data.gems) do
		local effect = gem.grantedEffect
		if effect and not effect.unsupported then
			gems[#gems + 1] = { id = id, name = gem.name, support = effect.support and true or false, color = effect.color }
		end
	end
	table.sort(gems, function(a, b) return a.name < b.name end)
	return gems
end

methods["skills.setGem"] = function(params)
	local group = editableGroup(params.group)
	local gem = group.gemList[tonumber(params.gem) or -1]
	if not gem then userError("That gem no longer exists.") end
	if params.level ~= nil then gem.level = math.max(1, math.floor(tonumber(params.level) or 1)) end
	if params.quality ~= nil then gem.quality = math.max(0, math.min(99, math.floor(tonumber(params.quality) or 0))) end
	if params.enabled ~= nil then gem.enabled = params.enabled and true or false end
	return afterSkillChange(group)
end

methods["skills.addGem"] = function(params)
	local tab = skillsTab()
	local group = editableGroup(params.group)
	local gemData = currentBuild().data.gems[params.gemId]
	if not gemData then userError("Unknown gem.") end
	local gem = {
		nameSpec = gemData.name,
		gemId = gemData.id,
		skillId = gemData.grantedEffectId,
		level = tab:ProcessGemLevel(gemData),
		quality = tab.defaultGemQuality or 0,
		enabled = true,
		enableGlobal1 = true,
		enableGlobal2 = false,
		count = 1,
	}
	table.insert(group.gemList, gem)
	return afterSkillChange(group)
end

methods["skills.removeGem"] = function(params)
	local group = editableGroup(params.group)
	local index = tonumber(params.gem) or -1
	if not group.gemList[index] then userError("That gem no longer exists.") end
	table.remove(group.gemList, index)
	return afterSkillChange(group)
end

methods["skills.setGroup"] = function(params)
	local group = groupAt(params.group)
	if params.enabled ~= nil then group.enabled = params.enabled and true or false end
	if params.includeInFullDps ~= nil then group.includeInFullDPS = params.includeInFullDps and true or false end
	if params.label ~= nil then group.label = tostring(params.label) end
	return afterSkillChange(group)
end

methods["skills.addGroup"] = function(params)
	local tab = skillsTab()
	local group = {
		label = params.label or "",
		enabled = true,
		gemList = { },
		mainActiveSkill = 1,
		mainActiveSkillCalcs = 1,
	}
	table.insert(tab.socketGroupList, group)
	return afterSkillChange(group)
end

methods["skills.removeGroup"] = function(params)
	local tab = skillsTab()
	local build = currentBuild()
	local index = tonumber(params.group) or -1
	editableGroup(index)
	table.remove(tab.socketGroupList, index)
	-- Keep the main skill pointing at the same group, as PoB does when a group is deleted.
	if build.mainSocketGroup == index then
		build.mainSocketGroup = 1
	elseif build.mainSocketGroup > index then
		build.mainSocketGroup = build.mainSocketGroup - 1
	end
	return afterSkillChange(nil)
end

methods["skills.undo"] = function()
	local tab = skillsTab()
	tab:Undo()
	local build = currentBuild()
	build.buildFlag = true
	runCallback("OnFrame")
	return { summary = summary(build), skills = methods["build.skills"]() }
end

methods["skills.redo"] = function()
	local tab = skillsTab()
	tab:Redo()
	local build = currentBuild()
	build.buildFlag = true
	runCallback("OnFrame")
	return { summary = summary(build), skills = methods["build.skills"]() }
end

-- ---- Item editing ----------------------------------------------------------
-- Pasting an item copied from the game (Ctrl+C) or from a trade site, seeing
-- what it would change in each slot it fits, and equipping or removing items.
-- Uses PoB's Item parser, ItemsTab:AddItem / slot:SetSelItemId and PoB's own
-- stat comparison, as PoB's Items tab does.

local function parseItem(text, exact)
	if type(text) ~= "string" or not text:match("%S") then
		userError("Paste an item first.")
	end
	local raw = text:gsub("\r\n", "\n")
	local ok, item = pcall(function() return new("Item"):Item(raw) end)
	if not ok or not item or not item.base then
		userError("That doesn't look like a Path of Exile item. Copy it in game with Ctrl+C, then paste it here.")
	end
	local itemsTab = currentBuild().itemsTab
	-- Like PoB's paste, keep the equipped item's anoint and Eldritch implicits on a
	-- new item that has none; not for an edited item (exact), which is as shown.
	if not exact then
		if itemsTab.CopyAnointsAndEldritchImplicits then
			itemsTab:CopyAnointsAndEldritchImplicits(item, main.migrateEldritchImplicits, false)
		elseif itemsTab.CopyAnointsAndAugments then -- Path of Exile 2
			itemsTab:CopyAnointsAndAugments(item, main.migrateAugments, false)
		end
	end
	item:NormaliseQuality()
	item:BuildModList()
	return item
end

local function captureCompare(build, calcBase, output, header)
	local lines = { }
	local tooltip = {
		AddLine = function(_, _, text)
			local tone = "note"
			if text:find(colorCodes.POSITIVE, 1, true) then tone = "positive"
			elseif text:find(colorCodes.NEGATIVE, 1, true) then tone = "negative"
			elseif text:match("^%^7Minion:") or text:match("^%^7Player:") then tone = "header" end
			lines[#lines + 1] = { text = stripColours(text), tone = tone }
		end,
		AddSeparator = function() end,
	}
	build:AddStatComparesToTooltip(tooltip, calcBase, output, header or "")
	-- The first line is the (empty) header we passed; drop it.
	if header == "" and lines[1] and lines[1].text == "" then table.remove(lines, 1) end
	return lines
end

-- What equipping a pasted item would do in each slot it fits, best slot first
-- (PoB's order: empty slots, similar items, then DPS and EHP).
methods["items.preview"] = function(params)
	local build = currentBuild()
	local itemsTab = build.itemsTab
	local item = parseItem(params.text, params.exact)
	itemsTab:UpdateSockets()
	local calcFunc, calcBase = build.calcsTab:GetMiscCalculator()
	local entries = { }
	for slotName, slot in pairs(itemsTab.slots) do
		local shown = not slot.shown or slot.shown()
		local rightSet = not slot.weaponSet or slot.weaponSet == (itemsTab.activeItemSet.useSecondWeaponSet and 2 or 1)
		if itemsTab:IsItemValidForSlot(item, slotName) and not slot.inactive and rightSet and shown then
			local selItem = itemsTab.items[slot.selItemId]
			local output = calcFunc({ repSlotName = slotName, repItem = item })
			entries[#entries + 1] = { slot = slot, selItem = selItem, output = output }
		end
	end
	table.sort(entries, function(a, b)
		local aEmpty, bEmpty = a.slot.selItemId == 0, b.slot.selItemId == 0
		if aEmpty ~= bEmpty then return aEmpty end
		local aDps = a.output.FullDPS or a.output.CombinedDPS or 0
		local bDps = b.output.FullDPS or b.output.CombinedDPS or 0
		if aDps ~= bDps then return aDps > bDps end
		return (a.output.TotalEHP or 0) > (b.output.TotalEHP or 0)
	end)
	local slots = { }
	for _, entry in ipairs(entries) do
		slots[#slots + 1] = {
			slot = entry.slot.slotName,
			label = entry.slot.label or entry.slot.slotName,
			replacing = entry.selItem and (entry.selItem.title or entry.selItem.name) or nil,
			replacingRarity = entry.selItem and entry.selItem.rarity or nil,
			lines = captureCompare(build, calcBase, entry.output, ""),
		}
	end
	return { item = describeItem(item), slots = slots }
end

local function afterItemChange()
	local build = currentBuild()
	local itemsTab = build.itemsTab
	itemsTab:PopulateSlots()
	itemsTab:AddUndoState()
	build.modFlag = true
	build.buildFlag = true
	runCallback("OnFrame")
	return {
		summary = summary(build),
		items = methods["build.items"](),
		canUndo = itemsTab.undo[2] ~= nil,
		canRedo = itemsTab.redo[1] ~= nil,
	}
end

methods["items.equip"] = function(params)
	local itemsTab = currentBuild().itemsTab
	local slot = itemsTab.slots[params.slot or ""]
	if not slot then userError("Unknown item slot.") end
	-- id: an item already saved in the build; text: a pasted one.
	local item = params.id and itemsTab.items[params.id] or (not params.id and parseItem(params.text, params.exact))
	if not item then userError("That item is no longer in the build.") end
	if not itemsTab:IsItemValidForSlot(item, slot.slotName) then
		userError("That item doesn't fit in " .. (slot.label or slot.slotName) .. ".")
	end
	if not params.id then itemsTab:AddItem(item, true) end
	slot:SetSelItemId(item.id)
	return afterItemChange()
end

methods["items.unequip"] = function(params)
	local itemsTab = currentBuild().itemsTab
	local slot = itemsTab.slots[params.slot or ""]
	if not slot then userError("Unknown item slot.") end
	slot:SetSelItemId(0)
	return afterItemChange()
end

methods["items.undo"] = function()
	local build = currentBuild()
	build.itemsTab:Undo()
	build.buildFlag = true
	runCallback("OnFrame")
	return { summary = summary(build), items = methods["build.items"](),
		canUndo = build.itemsTab.undo[2] ~= nil, canRedo = build.itemsTab.redo[1] ~= nil }
end

methods["items.redo"] = function()
	local build = currentBuild()
	build.itemsTab:Redo()
	build.buildFlag = true
	runCallback("OnFrame")
	return { summary = summary(build), items = methods["build.items"](),
		canUndo = build.itemsTab.undo[2] ~= nil, canRedo = build.itemsTab.redo[1] ~= nil }
end

-- ---- Configuration ---------------------------------------------------------
-- PoB's Configuration tab options (Modules/ConfigOptions.lua), with PoB's own
-- rules for which options are relevant to this build (each option control's
-- `shown` function), and setting them the way PoB's controls do.

local configOptions = require("Modules.ConfigOptions")

local function configText(value)
	if type(value) ~= "string" then return nil end
	return stripColours(value)
end

local function configList()
	local configTab = currentBuild().configTab
	local set = configTab.configSets[configTab.activeConfigSetId]
	local sections = { }
	local section
	for _, varData in ipairs(configOptions) do
		if varData.section then
			section = { name = varData.section, options = { } }
			sections[#sections + 1] = section
		elseif varData.var and section then
			local control = configTab.varControls[varData.var]
			local shown = true
			if control then
				if type(control.shown) == "function" then
					local ok, result = pcall(control.shown)
					shown = ok and result and true or false
				elseif control.shown == false then
					shown = false
				end
			end
			local value = set.input[varData.var]
			local default = configTab:GetDefaultState(varData.var, type(value))
			local list
			if varData.type == "list" and varData.list then
				list = { }
				for _, entry in ipairs(varData.list) do
					list[#list + 1] = { value = entry.val, label = configText(entry.label) or tostring(entry.val) }
				end
			end
			section.options[#section.options + 1] = {
				var = varData.var,
				type = varData.type,
				label = configText(varData.label),
				tooltip = configText(varData.tooltip),
				value = value,
				default = default,
				placeholder = set.placeholder[varData.var],
				changed = value ~= nil and value ~= default or nil,
				shown = shown,
				list = list,
			}
		end
	end
	-- Drop sections with nothing relevant to show.
	local result = { }
	for _, s in ipairs(sections) do
		for _, option in ipairs(s.options) do
			if option.shown then
				result[#result + 1] = s
				break
			end
		end
	end
	return result
end

methods["config.list"] = function()
	local configTab = currentBuild().configTab
	return { sections = configList(), canUndo = configTab.undo[2] ~= nil, canRedo = configTab.redo[1] ~= nil }
end

local function afterConfigChange()
	local build = currentBuild()
	local configTab = build.configTab
	configTab:AddUndoState()
	configTab:BuildModList()
	build.modFlag = true
	build.buildFlag = true
	runCallback("OnFrame")
	configTab:UpdateControls()
	return { summary = summary(build), config = methods["config.list"]() }
end

-- Sets one option. Value types follow the option: true/false for checkboxes,
-- a number (or null to clear) for number boxes, the list value for dropdowns.
methods["config.set"] = function(params)
	local build = currentBuild()
	local configTab = build.configTab
	local varData
	for _, entry in ipairs(configOptions) do
		if entry.var == params.var then varData = entry break end
	end
	if not varData then userError("Unknown configuration option.") end
	local set = configTab.configSets[configTab.activeConfigSetId]
	local value = params.value
	if varData.type == "check" then
		value = value and true or false
	elseif varData.type == "count" or varData.type == "integer" or varData.type == "countAllowZero" or varData.type == "float" then
		value = tonumber(value)
	elseif varData.type == "list" then
		local valid = false
		for _, entry in ipairs(varData.list or { }) do
			if entry.val == value then valid = true break end
		end
		if not valid then userError("That isn't one of the choices for this option.") end
	elseif varData.type == "text" then
		value = value ~= nil and tostring(value) or ""
	end
	set.input[varData.var] = value
	return afterConfigChange()
end

methods["config.undo"] = function()
	local build = currentBuild()
	build.configTab:Undo()
	build.configTab:BuildModList()
	build.buildFlag = true
	runCallback("OnFrame")
	build.configTab:UpdateControls()
	return { summary = summary(build), config = methods["config.list"]() }
end

methods["config.redo"] = function()
	local build = currentBuild()
	build.configTab:Redo()
	build.configTab:BuildModList()
	build.buildFlag = true
	runCallback("OnFrame")
	build.configTab:UpdateControls()
	return { summary = summary(build), config = methods["config.list"]() }
end

local running = true
-- ---- Unique item database --------------------------------------------------
-- PoB's unique database (main.uniqueDB, loaded over PoB's first frames) and its
-- "sort by" ranking (ItemDBControl:ListBuilder). Uniques are previewed and
-- equipped through items.preview / items.equip with their raw text.

local function waitForUniqueDB()
	for _ = 1, 2000 do
		if not main.uniqueDB.loading then return end
		runCallback("OnFrame")
	end
	userError("PoB's unique database didn't finish loading")
end

local function obtainable(item)
	local source = item.source or ""
	return not (source == "No longer obtainable" or (item.league and item.league == "Race Events"))
end

methods["items.uniqueDB"] = function()
	waitForUniqueDB()
	local list = { }
	for name, item in pairs(main.uniqueDB.list) do
		local function lines(modLines)
			local result = { }
			for _, modLine in ipairs(modLines or { }) do
				if item:CheckModLineVariant(modLine) then
					local text = itemLib.formatModLine(modLine)
					if text then result[#result + 1] = stripColours(text) end
				end
			end
			return result
		end
		local ok, slot = pcall(item.GetPrimarySlot, item)
		list[#list + 1] = {
			name = name,
			title = item.title,
			base = item.baseName,
			type = item.type,
			slot = ok and slot or nil,
			level = item.requirements and item.requirements.level or nil,
			league = item.league,
			source = item.source,
			obtainable = obtainable(item),
			variants = item.variantList and #item.variantList or nil,
			implicits = lines(item.implicitModLines),
			explicits = lines(item.explicitModLines),
			raw = item.raw,
		}
	end
	table.sort(list, function(a, b) return a.name < b.name end)
	local stats = { }
	for _, stat in ipairs(data.powerStatList) do
		if stat.stat and not stat.ignoreForItems then
			stats[#stats + 1] = { stat = stat.stat, label = stat.label }
		end
	end
	return { items = list, sortStats = stats }
end

-- params.names: uniques to rank; params.stat: a stat from sortStats. Returns,
-- for each, the best value of that stat over the slots it fits and the change
-- from the build as it is, exactly as PoB's item database sorts.
methods["items.rankUniques"] = function(params)
	waitForUniqueDB()
	local build = currentBuild()
	local itemsTab = build.itemsTab
	local statEntry
	for _, stat in ipairs(data.powerStatList) do
		if stat.stat == params.stat then statEntry = stat end
	end
	if not statEntry then userError("Unknown stat " .. tostring(params.stat)) end
	local useFullDPS = statEntry.stat == "FullDPS"
	local calcFunc, calcBase = build.calcsTab:GetMiscCalculator(build)
	local base = data.powerStatList.GetFromOutput(calcBase, statEntry)
	local results = { }
	for _, name in ipairs(params.names or { }) do
		local item = main.uniqueDB.list[name]
		if item then
			local best = -math.huge
			for slotName, slot in pairs(itemsTab.slots) do
				if itemsTab:IsItemValidForSlot(item, slotName) and not slot.inactive
					and (not slot.weaponSet or slot.weaponSet == (itemsTab.activeItemSet.useSecondWeaponSet and 2 or 1)) and slot.shown() then
					local output = calcFunc(item.base.flask and { toggleFlask = item } or item.base.tincture and { toggleTincture = item } or { repSlotName = slotName, repItem = item }, useFullDPS)
					best = math.max(best, data.powerStatList.GetFromOutput(output, statEntry))
				end
			end
			if best > -math.huge then
				results[#results + 1] = { name = name, value = cleanNumber(best), change = cleanNumber(best - base) }
			end
		end
	end
	return { stat = statEntry.stat, base = cleanNumber(base), results = results }
end

-- ---- Editing an item ---------------------------------------------------------
-- PoB's item editing popups, as data: anoint (ItemsTab:AnointDisplayItem and
-- anointItem), enchant (EnchantDisplayItem), corrupt (CorruptDisplayItem) and
-- "Add modifier..." (crafting bench, essence, prefix, suffix, custom), plus
-- removing an explicit line and setting quality. Edits take the item's text and
-- give back new text; the app previews and equips it like any other item.

local function isAnointableItem(item)
	return item and item.base and not item.base.cannotBeAnointed
		and item.base.subType ~= "Talisman"
		and (item.canBeAnointed or item.base.type == "Amulet")
end

local function itemLines(item, modLines)
	local lines = { }
	for _, modLine in ipairs(modLines or { }) do
		local text = item:CheckModLineVariant(modLine) and itemLib.formatModLine(modLine)
		if text then lines[#lines + 1] = stripColours(text) end
	end
	return lines
end

local function applyEdit(item, op)
	local kind = op.kind
	if kind == "anoint" then
		local slot = math.max(1, tonumber(op.slot) or 1)
		if #item.enchantModLines >= slot then table.remove(item.enchantModLines, slot) end
		local node = op.node and currentBuild().spec.tree.nodes[tonumber(op.node)]
		if node then
			local line = item.base.subType == "Blightcore" and ("1 Added Passive Skill is " .. node.dn) or ("Allocates " .. node.dn)
			table.insert(item.enchantModLines, math.min(slot, #item.enchantModLines + 1), { crafted = true, line = line })
		end
	elseif kind == "enchant" then
		local line = op.line
		local slot = math.max(1, tonumber(op.slot) or 1)
		if not line then
			if item.canHaveTwoEnchants and #item.enchantModLines >= slot then
				table.remove(item.enchantModLines, slot)
			else
				wipeTable(item.enchantModLines)
			end
		else
			local first, second = line:match("([^/]+)/([^/]+)")
			if first then
				item.enchantModLines = { { crafted = true, line = first }, { crafted = true, line = second } }
			else
				if not item.canHaveTwoEnchants and #item.enchantModLines > 1 then
					item.enchantModLines = { item.enchantModLines[1] }
				end
				if not item.canHaveTwoEnchants then slot = 1 end
				if #item.enchantModLines >= slot then table.remove(item.enchantModLines, slot) end
				table.insert(item.enchantModLines, math.min(slot, #item.enchantModLines + 1), { crafted = true, line = line })
			end
		end
	elseif kind == "corrupt" then
		item.corrupted = op.corrupted ~= false
		if op.mods then
			wipeTable(item.implicitModLines)
			for _, modId in ipairs(op.mods) do
				local mod = item.affixes[modId]
				if mod then
					for _, line in ipairs(mod) do
						local text = (mod.modTags and mod.modTags[1]) and ("{tags:" .. table.concat(mod.modTags, ",") .. "}" .. line) or line
						table.insert(item.implicitModLines, { line = text })
					end
				end
			end
		end
	elseif kind == "addMod" then
		local mod, flag
		if op.source == "bench" then
			mod = data.masterMods[tonumber(op.modId) or op.modId]
			if not mod then
				for _, craft in ipairs(data.masterMods) do
					if craft.id == op.modId then mod = craft end
				end
			end
			flag = "crafted"
		elseif op.source == "essence" then
			local essence = data.essences[op.modId]
			mod = essence and item.affixes[essence.mods[item.type]]
			flag = "custom"
		elseif op.source == "custom" then
			if type(op.line) == "string" and op.line:match("%S") then
				table.insert(item.explicitModLines, { line = op.line, custom = true })
			end
			return
		else
			mod = item.affixes[op.modId]
			flag = "custom"
		end
		if not mod then userError("That modifier isn't available for this item.") end
		local range = tonumber(op.range)
		for _, line in ipairs(mod) do
			if range then line = itemLib.applyRange(line, range) end
			table.insert(item.explicitModLines, { line = line, modTags = mod.modTags, [flag] = true })
		end
	elseif kind == "removeLine" then
		local index = tonumber(op.index)
		if index and item.explicitModLines[index] then table.remove(item.explicitModLines, index) end
	elseif kind == "quality" then
		item.quality = math.max(0, math.min(30, tonumber(op.value) or 0))
	elseif kind == "rename" then
		if type(op.title) == "string" and op.title:match("%S") and item.rarity ~= "UNIQUE" then item.title = op.title end
	else
		userError("Unknown edit " .. tostring(kind))
	end
end

local function editedItem(text, ops)
	local item = parseItem(text, true)
	local edited = new("Item"):Item(item:BuildRaw())
	for _, op in ipairs(ops or { }) do
		applyEdit(edited, op)
	end
	edited:BuildAndParseRaw()
	return new("Item"):Item(edited:BuildRaw())
end

-- Applies the edits in order. Returns the new text and the item.
methods["items.edit"] = function(params)
	local item = editedItem(params.text, params.ops)
	local raw = item:BuildRaw()
	local explicits = { }
	for i, modLine in ipairs(item.explicitModLines) do
		local text = item:CheckModLineVariant(modLine) and itemLib.formatModLine(modLine)
		if text then
			explicits[#explicits + 1] = { index = i, text = stripColours(text), crafted = modLine.crafted or nil, custom = modLine.custom or nil }
		end
	end
	local enchantSlots = item.canHaveFourEnchants and 4 or item.canHaveThreeEnchants and 3 or item.canHaveTwoEnchants and 2 or 1
	return {
		raw = raw,
		item = describeItem(item),
		explicitLines = explicits,
		anointable = isAnointableItem(item),
		anointSlots = enchantSlots,
		enchantable = item.enchantments ~= nil and next(item.enchantments) ~= nil,
		canHaveTwoEnchants = item.canHaveTwoEnchants or false,
		corrupted = item.corrupted or false,
		rarity = item.rarity,
		hasQuality = item.quality ~= nil,
		quality = item.quality,
	}
end

-- The choices for one kind of edit.
methods["items.editOptions"] = function(params)
	local item = parseItem(params.text, true)
	local kind = params.kind
	local options = { }
	if kind == "anoint" then
		if not isAnointableItem(item) then userError("This item can't be anointed.") end
		local spec = currentBuild().spec
		for id, node in pairs(spec.tree.nodes) do
			if node.recipe and #node.recipe >= 1 then
				options[#options + 1] = { id = tostring(id), name = node.dn, lines = node.sd, recipe = node.recipe, allocated = spec.allocNodes[id] and true or nil }
			end
		end
		table.sort(options, function(a, b) return a.name < b.name end)
		return { options = options }
	elseif kind == "enchant" then
		local enchantments = item.enchantments
		if not enchantments then userError("This item can't be enchanted.") end
		local bySkill = true
		for _, source in ipairs(data.enchantmentSource) do
			if enchantments[source.name] then bySkill = false end
		end
		local skills, used = { }, { }
		local list = enchantments
		if bySkill then
			for _, group in ipairs(currentBuild().skillsTab.socketGroupList) do
				for _, gem in ipairs(group.gemList) do
					for _, effect in ipairs(gem.gemData and gem.gemData.grantedEffectList or { }) do
						if not effect.support and enchantments[effect.name] then used[effect.name] = true end
					end
				end
			end
			for name in pairs(enchantments) do skills[#skills + 1] = { name = name, used = used[name] or nil } end
			table.sort(skills, function(a, b)
				if (a.used or false) ~= (b.used or false) then return a.used == true end
				return a.name < b.name
			end)
			local skill = params.skill
			if not skill or not enchantments[skill] then skill = skills[1] and skills[1].name end
			list = skill and enchantments[skill] or { }
			params.skill = skill
		end
		local sources = { }
		for _, source in ipairs(data.enchantmentSource) do
			if list[source.name] then sources[#sources + 1] = { name = source.name, label = source.label } end
		end
		local source = params.source
		if not source or not list[source] then source = sources[1] and sources[1].name end
		for _, line in ipairs(source and list[source] or { }) do
			options[#options + 1] = { id = line, name = line }
		end
		return { options = options, skills = bySkill and skills or nil, skill = params.skill, sources = sources, source = source }
	elseif kind == "corrupt" then
		for modId, mod in pairs(item.affixes or { }) do
			if type(mod) == "table" and mod.type == "Corrupted" and item:GetModSpawnWeight(mod) > 0 then
				options[#options + 1] = { id = modId, name = stripColours(table.concat(mod, " / ")), group = mod.group, level = mod.level }
			end
		end
		table.sort(options, function(a, b) return a.name < b.name end)
		return { options = options, maxImplicits = item.corruptImplicitCount or 2 }
	elseif kind == "addMod" then
		local source = params.source or "bench"
		if source == "bench" then
			local excludeGroups = { }
			for _, list in ipairs({ item.prefixes or { }, item.suffixes or { } }) do
				for _, affix in ipairs(list) do
					local mod = affix.modId and item.affixes and item.affixes[affix.modId]
					if mod and mod.group then excludeGroups[mod.group] = true end
				end
			end
			for i, craft in ipairs(data.masterMods) do
				if craft.types[item.type] and not excludeGroups[craft.group] then
					options[#options + 1] = { id = craft.id or tostring(i), name = stripColours(table.concat(craft, " / ")), type = craft.type, order = i }
				end
			end
			table.sort(options, function(a, b)
				if a.type ~= b.type then return a.type == "Prefix" end
				return a.order < b.order
			end)
		elseif source == "essence" then
			for id, essence in pairs(data.essences) do
				local mod = item.affixes and item.affixes[essence.mods[item.type]]
				if mod then
					options[#options + 1] = { id = id, name = essence.name .. ": " .. stripColours(table.concat(mod, " / ")), type = mod.type, tier = essence.tier, etype = essence.type }
				end
			end
			table.sort(options, function(a, b)
				if a.etype ~= b.etype then return a.etype > b.etype end
				return a.tier > b.tier
			end)
		elseif source == "prefix" or source == "suffix" then
			for modId, mod in pairs(item.affixes or { }) do
				if type(mod) == "table" and mod.type and mod.type:lower() == source and item:GetModSpawnWeight(mod) > 0 then
					options[#options + 1] = { id = modId, name = mod.affix .. ": " .. stripColours(table.concat(mod, " / ")), type = mod.type, level = mod.level, statOrder = mod.statOrder, count = #mod }
				end
			end
			table.sort(options, function(a, b)
				for i = 1, math.max(#a.statOrder, #b.statOrder) do
					if not a.statOrder[i] then return true elseif not b.statOrder[i] then return false
					elseif a.statOrder[i] ~= b.statOrder[i] then return a.statOrder[i] < b.statOrder[i] end
				end
				return a.level > b.level
			end)
			for _, option in ipairs(options) do option.statOrder = nil end
		end
		return { options = options }
	end
	userError("Unknown edit " .. tostring(kind))
end

-- What each candidate edit (applied on its own to the item) would change on a
-- stat, with the item in params.slot (or its usual slot).
methods["items.editRank"] = function(params)
	local build = currentBuild()
	local statEntry
	for _, stat in ipairs(data.powerStatList) do
		if stat.stat == params.stat then statEntry = stat end
	end
	if not statEntry then userError("Unknown stat " .. tostring(params.stat)) end
	local base = parseItem(params.text, true)
	local slotName = params.slot or build.itemsTab:GetComparisonSlotNameForItem(base, true)
	local calcFunc = build.calcsTab:GetMiscCalculator(build)
	local useFullDPS = statEntry.stat == "FullDPS"
	local function power(item)
		return data.powerStatList.GetFromOutput(calcFunc({ repSlotName = slotName, repItem = item }, useFullDPS), statEntry)
	end
	local raw = base:BuildRaw()
	local basePower = power(base)
	local changes = { }
	for i, op in ipairs(params.candidates or { }) do
		local item = new("Item"):Item(raw)
		local ok = pcall(applyEdit, item, op)
		if ok then
			item:BuildAndParseRaw()
			changes[i] = cleanNumber(power(item) - basePower)
		else
			changes[i] = 0
		end
	end
	return { stat = statEntry.stat, slot = slotName, changes = changes }
end

-- ---- The Calcs page ------------------------------------------------------------
-- PoB's Calcs tab: the sections of Modules/CalcSections as CalcsTab built them,
-- shown with PoB's own flag checks (CalcsTab:CheckFlag) and formatting
-- (formatCalcStr) against the Calcs environment (mode "CALCS", which follows the
-- tab's own skill choice and calculation mode). Clicking a cell gives the same
-- breakdown as PoB's (CalcBreakdownControl:SetBreakdownData on the cell).

local function calcsActor(calcsTab, minion)
	local env = calcsTab.calcsEnv
	if not env then return nil end
	return minion and env.minion or env.player
end

local function hexColour(code)
	local hex = type(code) == "string" and code:match("%^x(%x%x%x%x%x%x)")
	return hex and ("#" .. hex) or nil
end

methods["calcs.sections"] = function(params)
	local build = currentBuild()
	local calcsTab = build.calcsTab
	local changed = false
	if params.group and tonumber(params.group) and calcsTab.input.skill_number ~= tonumber(params.group) then
		calcsTab.input.skill_number = tonumber(params.group)
		changed = true
	end
	if params.mode and calcsTab.input.misc_buffMode ~= params.mode then
		calcsTab.input.misc_buffMode = params.mode
		changed = true
	end
	if changed then calcsTab:BuildOutput() end
	calcsTab.input.showMinion = params.minion and true or false
	local actor = calcsActor(calcsTab, params.minion)
	if not actor then userError("The calculations aren't ready yet.") end
	local sections = { }
	for si, section in ipairs(calcsTab.sectionList) do
		if section.id ~= "SkillSelect" and calcsTab:CheckFlag(section, actor) then
			local subs = { }
			for ssi, sub in ipairs(section.subSection) do
				local rows = { }
				for ri, rowData in ipairs(sub.data) do
					if calcsTab:CheckFlag(rowData, actor) then
						local cells = { }
						for ci, colData in ipairs(rowData) do
							if colData.format and calcsTab:CheckFlag(colData, actor) then
								local ok, text = pcall(formatCalcStr, colData.format, actor, colData)
								cells[#cells + 1] = {
									col = ci,
									text = ok and withSeparators(stripColours(tostring(text))) or "",
									breakdown = (colData[1] ~= nil or colData.breakdown ~= nil or colData.modName ~= nil) or nil,
								}
							end
						end
						if #cells > 0 then
							rows[#rows + 1] = { row = ri, label = stripColours(rowData.label or ""), cells = cells }
						end
					end
				end
				if #rows > 0 then
					local extra
					if sub.data.extra then
						local ok, text = pcall(formatCalcStr, sub.data.extra, actor)
						extra = ok and withSeparators(stripColours(tostring(text))) or nil
					end
					subs[#subs + 1] = { sub = ssi, label = stripColours(sub.label or ""), extra = extra, collapsed = sub.defaultCollapsed or nil, rows = rows }
				end
			end
			if #subs > 0 then
				sections[#sections + 1] = { section = si, id = section.id, group = section.group, colour = hexColour(section.colour), width = section.widthCols, subs = subs }
			end
		end
	end
	-- The skill the page is showing, and the choices.
	local groups = { }
	for i, group in ipairs(build.skillsTab.socketGroupList) do
		local ok, name = pcall(function() return group.displayLabel or group.label end)
		groups[#groups + 1] = { index = i, label = stripColours((ok and name) or ("Group " .. i)), enabled = group.enabled ~= false }
	end
	local modes = { }
	for _, mode in ipairs({ { "NORMAL", "Unbuffed" }, { "BUFFED", "Buffed" }, { "COMBAT", "In Combat" }, { "EFFECTIVE", "Effective DPS" } }) do
		modes[#modes + 1] = { id = mode[1], label = mode[2] }
	end
	return {
		sections = sections,
		groups = groups,
		group = calcsTab.input.skill_number,
		modes = modes,
		mode = calcsTab.input.misc_buffMode,
		hasMinion = calcsTab.calcsEnv.minion ~= nil,
		skill = actor.mainSkill and actor.mainSkill.activeEffect and actor.mainSkill.activeEffect.grantedEffect and actor.mainSkill.activeEffect.grantedEffect.name or nil,
	}
end

methods["calcs.breakdown"] = function(params)
	local build = currentBuild()
	local calcsTab = build.calcsTab
	calcsTab.input.showMinion = params.minion and true or false
	local section = calcsTab.sectionList[tonumber(params.section) or 0]
	local sub = section and section.subSection[tonumber(params.sub) or 0]
	local rowData = sub and sub.data[tonumber(params.row) or 0]
	local colData = rowData and rowData[tonumber(params.col) or 0]
	if not colData then userError("Unknown calculation.") end
	local control = calcsTab.controls.breakdown
	control.sourceData = nil
	control:SetBreakdownData(colData, false)
	local sections = captureBreakdown(control)
	control.sourceData = nil
	return { label = stripColours(rowData.label or ""), sections = sections }
end

-- ---- Trade search ---------------------------------------------------------------
-- PoB's trade search for an item slot. trade.query runs PoB's TradeQueryGenerator
-- (it weighs every mod by what it adds to the chosen stats and builds a "weighted
-- sum" search for the trade site); the app sends that search to the trade site,
-- and trade.evaluate turns the listings it gets back into items (as
-- TradeQueryRequests:FetchResultBlock does) and scores them for the slot.

local tradeHelpers = require("Classes.TradeHelpers")

local tradeInfluenceKeys = {
	shaper = "shaper", elder = "elder", adjudicator = "warlord", basilisk = "hunter",
	crusader = "crusader", eyrie = "redeemer", cleansing = "searing", tangle = "tangled",
}

local function tradeWeights(params)
	local weights = { }
	for _, w in ipairs(params.stats or { }) do
		for _, stat in ipairs(data.powerStatList) do
			if stat.stat == w.stat then
				weights[#weights + 1] = { label = stat.label, stat = stat.stat, weightMult = tonumber(w.weight) or 1, transform = stat.transform }
			end
		end
	end
	if #weights == 0 then
		weights = { { label = "Full DPS", stat = "FullDPS", weightMult = 1 }, { label = "Effective Hit Pool", stat = "TotalEHP", weightMult = 0.5 } }
	end
	return weights
end

methods["trade.slots"] = function()
	local build = currentBuild()
	local itemsTab = build.itemsTab
	local slots = { }
	for _, slot in ipairs(itemsTab.orderedSlots) do
		local shown = not slot.shown or slot.shown()
		if shown and not slot.inactive and not slot.slotName:find("Swap") then
			local item = itemsTab.items[slot.selItemId]
			local ok, category = pcall(tradeHelpers.getTradeCategory, slot.slotName, item)
			if (ok and category) or slot.slotName:find("Jewel") then
				slots[#slots + 1] = { slot = slot.slotName, label = slot.label or slot.slotName, item = item and (item.title or item.name) or nil, corrupted = item and item.corrupted or nil }
			end
		end
	end
	return { slots = slots }
end

methods["trade.query"] = function(params)
	local build = currentBuild()
	local itemsTab = build.itemsTab
	local slot = itemsTab.slots[params.slot or ""]
	if not slot then userError("Pick an item slot.") end
	local queryTab = build._exilebuilderTradeQuery
	if not queryTab then
		queryTab = new("TradeQuery"):TradeQuery(itemsTab)
		build._exilebuilderTradeQuery = queryTab
	end
	queryTab.pbLeague = params.league or "Standard"
	local generator = new("TradeQueryGenerator"):TradeQueryGenerator(queryTab)
	-- securable (instant buyout), available, onlineleague, online or any.
	generator.tradeTypes = { "securable", "available", "onlineleague", "online", "any" }
	generator.tradeTypeIndex = 2
	for i, t in ipairs(generator.tradeTypes) do
		if t == params.tradeType then generator.tradeTypeIndex = i end
	end
	local result
	generator.requesterContext = { }
	generator.requesterCallback = function(_, queryTable, errMsg)
		result = { query = queryTable, error = errMsg }
	end
	local options = {
		statWeights = tradeWeights(params),
		includeCorrupted = params.includeCorrupted ~= false,
		includeEldritch = params.includeEldritch and true or false,
		includeScourge = false,
		includeTalisman = params.includeTalisman and true or false,
		includeMirrored = params.includeMirrored and true or false,
		maxPrice = tonumber(params.maxPrice),
		maxPriceType = params.maxPriceType,
		maxLevel = tonumber(params.maxLevel),
		jewelType = params.jewelType or "Any",
	}
	local popups = #main.popups
	local ok, err = pcall(function()
		generator:StartQuery(slot, options)
		while generator.calcContext and generator.calcContext.co do
			generator:OnFrame()
		end
	end)
	while #main.popups > popups do main:ClosePopup() end
	if not ok then error(err, 0) end
	if not result then userError("PoB couldn't build a trade search for " .. (slot.label or slot.slotName) .. ".") end
	if result.error then userError(result.error) end
	-- The trade site's text for each weighted stat (from PoB's QueryMods data).
	local texts = { }
	local function scan(t, depth)
		if type(t) ~= "table" or depth > 4 then return end
		if t.tradeMod and t.tradeMod.id then texts[t.tradeMod.id] = t.tradeMod.text end
		for _, v in pairs(t) do if type(v) == "table" and v ~= t.tradeMod then scan(v, depth + 1) end end
	end
	pcall(scan, generator.modData, 0)
	local weights = { }
	for _, w in ipairs(generator.modWeights or { }) do
		if #weights >= 12 then break end
		local kind = tostring(w.tradeModId):match("^(%a+)%.")
		local label = texts[w.tradeModId] or w.tradeModId
		if kind and kind ~= "explicit" then label = label .. " (" .. kind .. ")" end
		weights[#weights + 1] = { label = label, weight = cleanNumber(w.weight) }
	end
	-- Without signing in, PoB opens the search on the trade site: the query goes in
	-- the link, compressed (TradeHelpers.B64GzipEncode).
	local query = json.encode(result.query)
	local league = (params.league or "Standard"):gsub("[^%w%-%.%_%~]", function(c) return string.format("%%%02X", string.byte(c)) end):gsub(" ", "+")
	local encoded = tradeHelpers.B64GzipEncode(query)
	local url = encoded and ("https://www.pathofexile.com/trade/search/" .. league .. "/" .. encoded) or nil
	return { query = query, url = url, slot = slot.slotName, weights = weights }
end

local function tradeItemText(item)
	local rawLines = { }
	table.insert(rawLines, "Rarity: " .. item.rarity)
	if item.name and item.name ~= "" then table.insert(rawLines, item.name) end
	table.insert(rawLines, item.typeLine)
	for _, property in ipairs(item.properties or { }) do
		local name = escapeGGGString(property.name)
		if property.values and property.values[1] then
			table.insert(rawLines, string.format("%s: %s", name, property.values[1][1]))
		else
			table.insert(rawLines, name)
		end
	end
	if item.ilvl then table.insert(rawLines, "Item Level: " .. item.ilvl) end
	if item.sockets then
		local colours = { }
		for _, socket in ipairs(item.sockets) do colours[#colours + 1] = socket.sColour end
		table.insert(rawLines, "Sockets: " .. table.concat(colours, "-"))
	end
	for _, field in ipairs({ "enchantMods", "implicitMods", "scourgeMods", "explicitMods" }) do
		item[field] = item[field] or { }
	end
	local function line(mod)
		if type(mod) == "string" then return escapeGGGString(mod) end
		local s = ""
		for flagName, flag in pairs(mod.flags or { }) do
			if flag then s = s .. "{" .. flagName .. "}" end
		end
		return s .. escapeGGGString(mod.description or "")
	end
	table.insert(rawLines, "Implicits: " .. (#item.enchantMods + #item.scourgeMods + #item.implicitMods))
	for _, mod in ipairs(item.enchantMods) do table.insert(rawLines, "{enchant}" .. line(mod)) end
	for _, mod in ipairs(item.scourgeMods) do table.insert(rawLines, "{scourge}" .. line(mod)) end
	for _, mod in ipairs(item.implicitMods) do table.insert(rawLines, line(mod)) end
	for _, mod in ipairs(item.explicitMods) do table.insert(rawLines, line(mod)) end
	for _, info in ipairs(itemLib.influenceInfo and itemLib.influenceInfo.all or { }) do -- none in PoE2
		local key = tradeInfluenceKeys[info.key]
		if key and ((item.influences and item.influences[key]) or item[key]) then
			table.insert(rawLines, info.display .. " Item")
		end
	end
	if item.duplicated then table.insert(rawLines, "Mirrored") end
	if item.corrupted then table.insert(rawLines, "Corrupted") end
	return table.concat(rawLines, "\n")
end

-- params.fetches: the trade site's fetch responses (JSON text); params.slot,
-- params.stats as for trade.query. Returns each listing as an item with its
-- price and what it would change in the slot, best first by PoB's weighting.
methods["trade.evaluate"] = function(params)
	local build = currentBuild()
	local itemsTab = build.itemsTab
	local slot = itemsTab.slots[params.slot or ""]
	if not slot then userError("Pick an item slot.") end
	local weights = tradeWeights(params)
	local calcFunc, baseOutput = build.calcsTab:GetMiscCalculator(build)
	local current = itemsTab.items[slot.selItemId]
	local currentOutput = current and baseOutput or baseOutput
	local results = { }
	for _, text in ipairs(params.fetches or { }) do
		local response = json.decode(text)
		for _, entry in ipairs(response and response.result or { }) do
			if entry and entry.item then
				local raw = tradeItemText(entry.item)
				local ok, item = pcall(function() return new("Item"):Item(raw) end)
				if ok and item and item.base then
					item:NormaliseQuality()
					item:BuildModList()
					local output = calcFunc({ repSlotName = slot.slotName, repItem = item }, true)
					local changes = { }
					local weighted = 0
					for _, w in ipairs(weights) do
						local before = data.powerStatList.GetFromOutput(currentOutput, w, true)
						local after = data.powerStatList.GetFromOutput(output, w, true)
						changes[#changes + 1] = { stat = w.stat, label = w.label, change = cleanNumber(after - before), percent = before ~= 0 and cleanNumber((after - before) / math.abs(before) * 100) or nil }
						if before ~= 0 and before ~= math.huge and after ~= math.huge then
							weighted = weighted + (after - before) / math.abs(before) * w.weightMult
						end
					end
					local listing = entry.listing or { }
					local price = listing.price or { }
					results[#results + 1] = {
						id = entry.id,
						raw = raw,
						name = item.title or item.name,
						base = item.baseName,
						rarity = item.rarity,
						amount = price.amount,
						currency = price.currency,
						priceType = price.type,
						whisper = listing.whisper,
						seller = listing.account and listing.account.name or nil,
						changes = changes,
						score = cleanNumber(weighted * 100),
					}
				end
			end
		end
	end
	table.sort(results, function(a, b) return (a.score or 0) > (b.score or 0) end)
	return { slot = slot.slotName, results = results }
end

-- ---- Timeless jewel search ---------------------------------------------------
-- PoB's "Find a Timeless Jewel" (TreeTab:FindTimelessJewel) is one large popup.
-- Rather than copy its search, the bridge opens the popup headless, sets its
-- controls as a user would, presses Search, reads build.timelessData's results
-- and closes it again. The choices persist in build.timelessData as in PoB.

local function withTimelessPopup(params, action)
	local build = currentBuild()
	build.treeTab:FindTimelessJewel()
	local popup = main.popups[1]
	local controls = popup and popup.controls
	if not controls or not controls.jewelSelect then
		if popup then main:ClosePopup() end
		userError("PoB's Timeless jewel search didn't open.")
	end
	local ok, result = pcall(function()
		local function choose(control, index)
			index = tonumber(index)
			if index and control.list[index] and control.selIndex ~= index then control:SetSel(index) end
		end
		choose(controls.jewelSelect, params.jewelType)
		choose(controls.conquerorSelect, params.conqueror)
		choose(controls.socketSelect, params.socket)
		return action(build, controls)
	end)
	-- Close every popup the search opened.
	while main.popups[1] do main:ClosePopup() end
	if not ok then error(result, 0) end
	return result
end

local function timelessChoices(build, controls)
	local function labels(control)
		local list = { }
		for i, entry in ipairs(control.list or { }) do
			local label = type(entry) == "table" and (entry.label or entry.name) or tostring(entry)
			list[#list + 1] = { index = i, label = stripColours(tostring(label)):gsub("%s%s+", "  "), id = type(entry) == "table" and entry.id or nil }
		end
		return list
	end
	local stats = { }
	for i, entry in ipairs(controls.nodeSelect.list or { }) do
		if type(entry) == "table" and entry.id then
			local label = stripColours(entry.label or ""):gsub("%s%s+", " — ")
			stats[#stats + 1] = { id = tostring(entry.id), label = label, descriptions = entry.descriptions }
		end
	end
	return {
		jewelTypes = labels(controls.jewelSelect),
		jewelType = controls.jewelSelect.selIndex,
		conquerors = labels(controls.conquerorSelect),
		conqueror = controls.conquerorSelect.selIndex,
		sockets = labels(controls.socketSelect),
		socket = controls.socketSelect.selIndex,
		stats = stats,
	}
end

methods["timeless.options"] = function(params)
	if IS_POE2 then userError("The Timeless jewel finder isn't available for Path of Exile 2 builds yet.") end
	return withTimelessPopup(params, timelessChoices)
end

-- params.stats: { id, weight, weight2, min } rows, as the popup's search list.
methods["timeless.search"] = function(params)
	return withTimelessPopup(params, function(build, controls)
		local lines = { }
		for _, row in ipairs(params.stats or { }) do
			if row.id then
				lines[#lines + 1] = string.format("%s, %s, %s, %s", row.id, tonumber(row.weight) or 1, tonumber(row.weight2) or 0, tonumber(row.min) or 0)
			end
		end
		if #lines == 0 then userError("Choose at least one stat to search for.") end
		controls.searchList:SetText(table.concat(lines, "\n"), true)
		if controls.socketFilter then
			controls.socketFilter.state = params.onlyAllocated and true or false
		end
		build.timelessData.socketFilterDistance = tonumber(params.distance) or 0
		local started = os.clock()
		controls.searchButton.onClick()
		local results = { }
		local shared = build.timelessData.sharedResults
		local listControl = controls.searchResults
		listControl.sharedList = shared
		for i, result in ipairs(build.timelessData.searchResults or { }) do
			if i > (tonumber(params.limit) or 100) then break end
			local matches = { }
			for id, desired in pairs(shared.desiredNodes or { }) do
				if result[id] then
					matches[#matches + 1] = { stat = desired.displayName, nodes = result[id].targetNodeNames }
				end
			end
			local item = listControl:GetJewelItem(result)
			local socketId = result.socketId or (shared.socket and shared.socket.id)
			local socket = socketId and build.itemsTab.sockets[socketId]
			results[#results + 1] = {
				seed = result.seed,
				total = cleanNumber(result.total),
				socket = result.socketLabel or (shared.socket and shared.socket.label),
				socketId = socketId,
				slot = socket and socket.slotName or nil,
				matches = matches,
				raw = type(item) == "table" and item:BuildRaw() or item,
			}
		end
		local choices = timelessChoices(build, controls)
		choices.results = results
		choices.count = #(build.timelessData.searchResults or { })
		choices.seconds = cleanNumber(os.clock() - started)
		return choices
	end)
end

-- ---- Node power (PoB's tree heat map) ---------------------------------------
-- CalcsTab:PowerBuilder works out, for every passive, what allocating it (or,
-- for allocated ones, removing it) changes: on one stat, or PoB's combined
-- offence/defence score when no stat is given. It normally runs a slice per
-- frame; here it runs to the end. Values: single = the node alone, path = with
-- the nodes on the way (for allocated nodes, with the nodes that depend on it).

-- It takes several seconds, so it runs in slices: call with start = true (and
-- the stat) to begin, then again without start until done is true. Each call
-- works for about params.budget ms and returns the progress.
methods["tree.power"] = function(params)
	local build = currentBuild()
	local calcsTab = build.calcsTab
	if params.start or not calcsTab.powerBuilder then
		local statEntry
		if params.stat and params.stat ~= "" then
			for _, stat in ipairs(data.powerStatList) do
				if stat.stat == params.stat then statEntry = stat end
			end
			if not statEntry then userError("Unknown stat " .. tostring(params.stat)) end
		end
		if params.start or calcsTab.powerStat ~= statEntry or not calcsTab._exilebuilderPowerDone then
			calcsTab.powerStat = statEntry
			calcsTab.powerBuildFlag = true
			calcsTab._exilebuilderPowerDone = false
			calcsTab._exilebuilderProgress = 0
			build.powerBuilderProgressCallback = function(percent) calcsTab._exilebuilderProgress = percent end
		end
	end
	local budget = (tonumber(params.budget) or 400) / 1000
	local started = os.clock()
	-- Headless PoB's GetTime always says 0, so the builder would never pause;
	-- give it a real clock while it runs (only here, so nothing else changes).
	local stubTime = GetTime
	GetTime = function() return os.clock() * 1000 end
	local ok, err = pcall(function()
		while (calcsTab.powerBuildFlag or calcsTab.powerBuilder) and os.clock() - started < budget do
			calcsTab:BuildPower()
		end
	end)
	GetTime = stubTime
	if not ok then error(err, 0) end
	if calcsTab.powerBuildFlag or calcsTab.powerBuilder then
		return { done = false, progress = calcsTab._exilebuilderProgress or 0 }
	end
	calcsTab._exilebuilderPowerDone = true
	local statEntry = calcsTab.powerStat
	local nodes = { }
	for id, node in pairs(build.spec.nodes) do
		local power = node.power
		if power and (power.singleStat or power.offence) and node.type ~= "ClassStart" and node.type ~= "AscendClassStart" then
			nodes[#nodes + 1] = {
				id = id,
				allocated = node.alloc and true or false,
				single = power.singleStat and cleanNumber(power.singleStat) or nil,
				path = power.pathPower and cleanNumber(power.pathPower) or nil,
				offence = power.offence and cleanNumber(power.offence) or nil,
				defence = power.defence and cleanNumber(power.defence) or nil,
				distance = power.distance,
			}
		end
	end
	local max = calcsTab.powerMax or { }
	return {
		done = true,
		progress = 100,
		stat = statEntry and statEntry.stat or nil,
		label = statEntry and statEntry.label or "Offence and defence",
		max = {
			single = cleanNumber(max.singleStat or 0),
			offence = cleanNumber(max.offence or 0),
			defence = cleanNumber(max.defence or 0),
		},
		nodes = nodes,
	}
end

-- ---- Crafting a rare -----------------------------------------------------------
-- PoB's crafting (ItemsTab:CraftItem and the affix dropdowns): a rare made from a
-- base with chosen prefixes and suffixes. The app sends the whole recipe with
-- each call: base, item level, quality, influences and the chosen affixes as
-- { modId, range }. The finished item goes through items.preview / items.equip
-- like a pasted one; its text keeps the recipe (Crafted / Prefix / Suffix lines),
-- as PoB saves crafted items.

local craftExcluded = { ["Flask"] = true, ["Tincture"] = true, ["Jewel: Charm"] = true, ["Viscera"] = true, ["Jewel: Timeless"] = true, ["Fishing Rod"] = true }

methods["craft.bases"] = function()
	local types = { }
	for _, typeName in ipairs(data.itemBaseTypeList) do
		local baseType = typeName:match("^([^:]+)")
		if not craftExcluded[typeName] and not craftExcluded[baseType] then
			local bases = { }
			for _, entry in ipairs(data.itemBaseLists[typeName]) do
				local base = entry.base
				if not base.flask and not base.tincture then
					bases[#bases + 1] = {
						name = entry.name,
						label = entry.label,
						level = base.req and base.req.level or 1,
						implicit = base.implicit and stripColours(base.implicit) or nil,
					}
				end
			end
			if #bases > 0 then types[#types + 1] = { type = typeName, bases = bases } end
		end
	end
	local influences = { }
	for _, info in ipairs(itemLib.influenceInfo and itemLib.influenceInfo.all or { }) do -- none in PoE2
		influences[#influences + 1] = { key = info.key, name = info.display }
	end
	local stats = { }
	for _, stat in ipairs(data.powerStatList) do
		if stat.stat and not stat.ignoreForItems then
			stats[#stats + 1] = { stat = stat.stat, label = stat.label }
		end
	end
	return { types = types, influences = influences, sortStats = stats }
end

-- Builds the item a recipe describes (as ItemsTab:CraftItem's makeItem, then Craft()).
local function craftItem(params)
	local base = data.itemBases[params.base or ""]
	if not base then userError("Pick a base item first.") end
	local item = new("Item"):Item()
	item.name = params.base
	item.base = base
	item.baseName = params.base
	item.buffModLines, item.enchantModLines, item.classRequirementModLines = { }, { }, { }
	item.scourgeModLines, item.implicitModLines, item.explicitModLines, item.crucibleModLines = { }, { }, { }, { }
	local noQuality = base.type == "Amulet" or base.type == "Belt" or base.type == "Jewel" or base.type == "Quiver" or base.type == "Ring" or base.type == "Graft"
	item.quality = not noQuality and math.max(0, math.min(30, tonumber(params.quality) or 20)) or nil
	item.crafted = true
	item.rarity = "RARE"
	item.title = (type(params.title) == "string" and params.title:match("%S")) and params.title or "New Item"
	item.itemLevel = math.max(1, math.min(100, tonumber(params.itemLevel) or 86))
	for _, key in ipairs(params.influences or { }) do
		for _, info in ipairs(itemLib.influenceInfo and itemLib.influenceInfo.all or { }) do -- none in PoE2
			if info.key == key then item[key] = true end
		end
	end
	if base.implicit then
		local implicitIndex = 1
		for line in base.implicit:gmatch("[^\n]+") do
			local modList, extra = modLib.parseMod(line)
			table.insert(item.implicitModLines, { line = line, extra = extra, modList = modList or { }, modTags = base.implicitModTypes and base.implicitModTypes[implicitIndex] or { } })
			implicitIndex = implicitIndex + 1
		end
	end
	item:NormaliseQuality()
	item:BuildAndParseRaw()
	-- Cluster jewels: the added passives' skill and count, as ItemsTab:CraftClusterJewel.
	if item.clusterJewel then
		local unavailable = { affliction_strength = true, affliction_dexterity = true, affliction_intelligence = true }
		local skillId = params.clusterSkill
		if not (skillId and item.clusterJewel.skills[skillId] and not unavailable[skillId]) then
			local names = { }
			for id, skill in pairs(item.clusterJewel.skills) do
				if not unavailable[id] then names[#names + 1] = { id = id, name = skill.name } end
			end
			table.sort(names, function(a, b) return a.name < b.name end)
			skillId = names[1] and names[1].id
		end
		item.clusterJewelSkill = skillId
		local cj = item.clusterJewel
		item.clusterJewelNodeCount = math.min(math.max(tonumber(params.clusterNodeCount) or cj.maxNodes, cj.minNodes), cj.maxNodes)
		wipeTable(item.enchantModLines)
		table.insert(item.enchantModLines, { line = "Adds " .. item.clusterJewelNodeCount .. " Passive Skills", crafted = true })
		if cj.size == "Large" then
			table.insert(item.enchantModLines, { line = "2 Added Passive Skills are Jewel Sockets", crafted = true })
		elseif cj.size == "Medium" then
			table.insert(item.enchantModLines, { line = "1 Added Passive Skill is a Jewel Socket", crafted = true })
		end
		local skill = skillId and cj.skills[skillId]
		if skill then table.insert(item.enchantModLines, { line = table.concat(skill.enchant, "\n"), crafted = true }) end
		item:BuildAndParseRaw()
	end
	-- The chosen affixes (unknown ids are dropped).
	for _, kind in ipairs({ "prefixes", "suffixes" }) do
		local limit = item[kind].limit or (item.affixLimit / 2)
		for i = 1, limit do
			local chosen = params[kind] and params[kind][i]
			local modId = type(chosen) == "table" and chosen.modId
			if modId and item.affixes[modId] then
				item[kind][i] = { modId = modId, range = math.max(0, math.min(1, tonumber(chosen.range) or 0.5)) }
			else
				item[kind][i] = { modId = "None" }
			end
		end
	end
	item:Craft()
	return new("Item"):Item(item:BuildRaw())
end

-- A mod's influence (Shaper, Elder...) when it can only roll on influenced bases.
local function modInfluence(item, mod)
	local tags = item.base.influenceTags
	if not tags or not mod.weightKey then return nil end
	for i, key in ipairs(mod.weightKey) do
		if (mod.weightVal[i] or 0) > 0 then
			for _, info in ipairs(itemLib.influenceInfo and itemLib.influenceInfo.all or { }) do -- none in PoE2
				if tags[info.key] == key then return info.display end
			end
		end
	end
	return nil
end

local function seriesLabel(mod, several)
	local label = stripColours(table.concat(mod, " / "))
	if several then
		label = label:gsub("%(%-?[%d%.]+%-%-?[%d%.]+%)", "#"):gsub("%-?%d+%.?%d*", "#")
	end
	return label
end

-- Every affix that can roll on the recipe's item (at its item level and
-- influences), grouped as PoB's dropdowns group them: one entry per series of
-- tiers, best tier first. The finished item comes back too.
methods["craft.mods"] = function(params)
	local item = craftItem(params)
	local extraTags = { }
	local cluster
	if item.clusterJewel then
		local cj = item.clusterJewel
		local skill = item.clusterJewelSkill and cj.skills[item.clusterJewelSkill]
		if skill then extraTags[skill.tag] = true end
		local unavailable = { affliction_strength = true, affliction_dexterity = true, affliction_intelligence = true }
		local skills = { }
		for id, sk in pairs(cj.skills) do
			if not unavailable[id] then skills[#skills + 1] = { id = id, name = sk.name, stats = sk.stats } end
		end
		table.sort(skills, function(a, b) return a.name < b.name end)
		cluster = { skills = skills, skill = item.clusterJewelSkill, minNodes = cj.minNodes, maxNodes = cj.maxNodes, nodeCount = item.clusterJewelNodeCount, size = cj.size }
	end
	for _, kind in ipairs({ "prefixes", "suffixes" }) do
		for _, affix in ipairs(item[kind]) do
			local mod = item.affixes[affix.modId]
			for _, tag in ipairs(mod and mod.tags or { }) do extraTags[tag] = true end
		end
	end
	local candidates = { }
	for modId, mod in pairs(item.affixes) do
		if type(mod) == "table" and (mod.type == "Prefix" or mod.type == "Suffix")
			and not item:CheckIfModIsDelve(mod) and item:CanHaveMod(mod, extraTags) then
			candidates[#candidates + 1] = modId
		end
	end
	table.sort(candidates, function(a, b)
		local modA, modB = item.affixes[a], item.affixes[b]
		for i = 1, math.max(#modA, #modB) do
			if not modA[i] then return true
			elseif not modB[i] then return false
			elseif modA.statOrder[i] ~= modB.statOrder[i] then return modA.statOrder[i] < modB.statOrder[i] end
		end
		if modA.level ~= modB.level then return modA.level < modB.level end
		return a < b
	end)
	local series, last = { }, nil
	for _, modId in ipairs(candidates) do
		local mod = item.affixes[modId]
		if not last or last.type ~= mod.type or not tableDeepEquals(last.statOrder, mod.statOrder) then
			last = { type = mod.type, statOrder = mod.statOrder, group = mod.group, mods = { } }
			series[#series + 1] = last
		end
		table.insert(last.mods, modId)
	end
	local list = { }
	for _, entry in ipairs(series) do
		local tiers = { }
		local count = #entry.mods
		for i = count, 1, -1 do
			local modId = entry.mods[i]
			local mod = item.affixes[modId]
			if mod.level <= item.itemLevel then
				local lines = { }
				for _, line in ipairs(mod) do lines[#lines + 1] = stripColours(line) end
				tiers[#tiers + 1] = { modId = modId, tier = count - i + 1, level = mod.level, name = mod.affix, lines = lines }
			end
		end
		if #tiers > 0 then
			local top = item.affixes[entry.mods[count]]
			list[#list + 1] = {
				key = entry.type .. ":" .. table.concat(entry.statOrder, ","),
				type = entry.type,
				group = entry.group,
				label = seriesLabel(top, count > 1),
				influence = modInfluence(item, top),
				tags = top.modTags,
				tiers = tiers,
			}
		end
	end
	local prefixLimit = item.prefixes.limit or (item.affixLimit / 2)
	local suffixLimit = item.suffixes.limit or (item.affixLimit / 2)
	return {
		prefixLimit = prefixLimit,
		suffixLimit = suffixLimit,
		mods = list,
		raw = item:BuildRaw(),
		item = describeItem(item),
		cluster = cluster,
	}
end

-- What each affix series (its best tier at the item level, at the given roll)
-- would add to a stat, with the crafted item in its slot: PoB's "sort by" for
-- the affix dropdowns. params: the recipe plus stat, keys (series to rank,
-- from craft.mods) and kind ("prefixes" / "suffixes": the open slot to try).
methods["craft.rank"] = function(params)
	local build = currentBuild()
	local itemsTab = build.itemsTab
	local statEntry
	for _, stat in ipairs(data.powerStatList) do
		if stat.stat == params.stat then statEntry = stat end
	end
	if not statEntry then userError("Unknown stat " .. tostring(params.stat)) end
	local item = craftItem(params)
	local slotName = itemsTab:GetComparisonSlotNameForItem(item, true)
	local calcFunc = build.calcsTab:GetMiscCalculator(build)
	local useFullDPS = statEntry.stat == "FullDPS"
	local function power(subject)
		return data.powerStatList.GetFromOutput(calcFunc({ repSlotName = slotName, repItem = subject }, useFullDPS), statEntry)
	end
	local basePower = power(item)
	local results = { }
	for _, wanted in ipairs(params.mods or { }) do
		local mod = item.affixes[wanted]
		if mod then
			local count = #mod
			for _, line in ipairs(mod) do
				local rangedLine = itemLib.applyRange(line, tonumber(params.range) or 0.5, 1, 1)
				local modList, extra = modLib.parseMod(rangedLine)
				local modLine = { line = line, modList = modList, extra = extra, modTags = mod.modTags }
				modLine[mod.type] = true
				table.insert(item.explicitModLines, modLine)
			end
			item:BuildModList()
			results[wanted] = cleanNumber(power(item) - basePower)
			for _ = 1, count do table.remove(item.explicitModLines, #item.explicitModLines) end
		end
	end
	item:BuildModList()
	return { stat = statEntry.stat, slot = slotName, base = cleanNumber(basePower), changes = asObject(results) }
end

-- ---- Compare with another build ---------------------------------------------
-- PoB's Compare tab: a second build loaded beside the open one, and PoB's
-- "power report" (CompareTab:ComparePowerBuilder), which works out what
-- adopting each of its differences (passives, items, jewels, gems, supports,
-- config) would change on a chosen stat. The app sends the other build's XML
-- with each call; it's loaded again only when it or the open build changed.

local CLUSTER_NODE_OFFSET = 65536

local function compareEntry(params)
	local build = currentBuild()
	local tab = build.compareTab
	local xml = params.xml
	if type(xml) == "string" and xml ~= "" and (tab._exilebuilderXml ~= xml or not tab:GetActiveCompare()) then
		tab.compareEntries = { }
		tab._exilebuilderXml = nil
		if not tab:ImportBuild(xml, params.label or "Original build") then
			userError("PoB couldn't load the build to compare with")
		end
		tab._exilebuilderXml = xml
	end
	local entry = tab:GetActiveCompare()
	if not entry then userError("Choose a build to compare with first") end
	return build, tab, entry
end

-- The other build's class, level, main skill and sidebar stats.
methods["compare.load"] = function(params)
	local _, _, entry = compareEntry(params)
	local ok, stats = pcall(sidebarStats, entry)
	local spec = entry.spec
	local mainSkill
	pcall(function() mainSkill = mainSkillName(entry) end)
	return {
		className = spec and spec.curClassName,
		ascendancy = spec and spec.curAscendClassName,
		level = entry.characterLevel,
		mainSkill = mainSkill,
		stats = ok and stats or { },
	}
end

-- Passives the other build has that the open one doesn't (missing), and the
-- open build's passives the other doesn't have (extra). Main tree only.
methods["compare.treeDiff"] = function(params)
	local build, _, entry = compareEntry(params)
	local mine, theirs = build.spec.allocNodes, entry.spec and entry.spec.allocNodes or { }
	local function diff(a, b)
		local list = { }
		for id, node in pairs(a) do
			if type(id) == "number" and id < CLUSTER_NODE_OFFSET and not b[id]
				and node.type ~= "ClassStart" and node.type ~= "AscendClassStart" then
				list[#list + 1] = id
			end
		end
		table.sort(list)
		return list
	end
	local all = { }
	for id in pairs(theirs) do
		if type(id) == "number" and id < CLUSTER_NODE_OFFSET then all[#all + 1] = id end
	end
	table.sort(all)
	return { missing = diff(theirs, mine), extra = diff(mine, theirs), theirs = all }
end

methods["compare.report"] = function(params)
	local build, tab, entry = compareEntry(params)
	local statEntry
	for _, stat in ipairs(data.powerStatList) do
		if stat.stat == (params.stat or "FullDPS") then statEntry = stat end
	end
	if not statEntry then userError("Unknown stat " .. tostring(params.stat)) end
	tab:ComparePowerBuilder(entry, statEntry, { treeNodes = true, items = true, skillGems = true, supportGems = true, config = true })

	-- What each suggestion needs for its action button.
	local cMain = entry.skillsTab and entry.skillsTab.socketGroupList[entry.mainSocketGroup]
	local pInput = build.configTab.input
	local cInput = entry.configTab and entry.configTab.input or { }
	local results = { }
	for _, r in ipairs(tab.comparePowerResults or { }) do
		local row = {
			category = r.category,
			name = stripColours(r.name or ""),
			impact = cleanNumber(r.impact or 0),
			impactText = r.impactStr and stripColours(r.impactStr) or nil,
			impactPercent = r.impactPercent and cleanNumber(r.impactPercent) or nil,
			points = r.pathDist,
			perPoint = r.perPointStr and stripColours(r.perPointStr) or nil,
			nodeId = r.nodeId,
			slot = r.slotName,
		}
		if r.itemObj then
			local ok, raw = pcall(r.itemObj.BuildRaw, r.itemObj)
			row.itemText = ok and raw or nil
		end
		if r.category == "Support gem" and cMain then
			for _, gem in ipairs(cMain.gemList or { }) do
				local ge = tab:GetGemGrantedEffect(gem)
				if ge and (ge.name or gem.nameSpec) == r.name and gem.gemData then
					row.gemId = gem.gemData.id
					row.group = build.mainSocketGroup
					break
				end
			end
		elseif r.category == "Config" then
			for _, varData in ipairs(tab.configOptions or { }) do
				local label = varData.label or varData.var
				if varData.var and row.name:sub(1, #label + 3) == label .. "  (" and pInput[varData.var] ~= cInput[varData.var] then
					row.configVar = varData.var
					row.configValue = cInput[varData.var]
					row.configClear = cInput[varData.var] == nil or nil
					break
				end
			end
		end
		results[#results + 1] = row
	end
	table.sort(results, function(a, b) return a.impact > b.impact end)
	return { stat = statEntry.stat, label = statEntry.label, results = results }
end

methods["compare.clear"] = function()
	local tab = currentBuild().compareTab
	tab.compareEntries = { }
	tab._exilebuilderXml = nil
	return { }
end

-- ---- Sets, loadouts and notes ----------------------------------------------
-- A build can hold several passive trees, item sets, skill sets and config
-- sets; PoB's loadouts switch matching ones together. Item, skill and config
-- sets are changed through PoB's own set services (ItemSetService and co.);
-- tree sets follow PoB's tree set list (PassiveSpecListControl).

local function setList(order, sets, active)
	local list = { }
	for _, id in ipairs(order) do
		list[#list + 1] = { id = id, title = sets[id] and sets[id].title or "Default" }
	end
	return { active = active, list = list }
end

local function setsInfo(build)
	local treeTab = build.treeTab
	local trees = { active = treeTab.activeSpec, list = { } }
	for i, spec in ipairs(treeTab.specList) do
		local version = spec.treeVersion ~= latestTreeVersion and treeVersions[spec.treeVersion] and treeVersions[spec.treeVersion].display or nil
		trees.list[#trees.list + 1] = { id = i, title = spec.title or "Default", treeVersion = version }
	end
	build:SyncLoadouts()
	local loadouts = { }
	local dropdown = build.controls.buildLoadouts
	for i, name in ipairs(dropdown.list or { }) do
		if type(name) == "string" and not name:match("^%^7%^7") and name ~= "No Loadouts" then
			loadouts[#loadouts + 1] = { name = name, active = dropdown.selIndex == i }
		end
	end
	return {
		tree = trees,
		item = setList(build.itemsTab.itemSetOrderList, build.itemsTab.itemSets, build.itemsTab.activeItemSetId),
		skill = setList(build.skillsTab.skillSetOrderList, build.skillsTab.skillSets, build.skillsTab.activeSkillSetId),
		config = setList(build.configTab.configSetOrderList, build.configTab.configSets, build.configTab.activeConfigSetId),
		loadouts = loadouts,
	}
end

local function afterSetChange(build)
	build.modFlag = true
	build.buildFlag = true
	recalculate(build)
	return { summary = summary(build), sets = setsInfo(build) }
end

methods["build.sets"] = function()
	return setsInfo(currentBuild())
end

-- params.kind: "tree", "item", "skill" or "config"; params.id: the set's id.
methods["build.setActiveSet"] = function(params)
	local build = currentBuild()
	local id = tonumber(params.id)
	if params.kind == "tree" then
		if not (id and build.treeTab.specList[id]) then userError("Unknown tree set") end
		build.treeTab:SetActiveSpec(id)
	elseif params.kind == "item" then
		if not (id and build.itemsTab.itemSets[id]) then userError("Unknown item set") end
		build.itemsTab:SetActiveItemSet(id)
	elseif params.kind == "skill" then
		if not (id and build.skillsTab.skillSets[id]) then userError("Unknown skill set") end
		build.skillsTab:SetActiveSkillSet(id)
	elseif params.kind == "config" then
		if not (id and build.configTab.configSets[id]) then userError("Unknown config set") end
		build.configTab:SetActiveConfigSet(id)
	else
		userError("Unknown kind of set: " .. tostring(params.kind))
	end
	return afterSetChange(build)
end

methods["build.setLoadout"] = function(params)
	local build = currentBuild()
	build:SyncLoadouts()
	local loadout = build:GetLoadoutByName(tostring(params.name or ""))
	if not loadout or not loadout.specId then userError("Unknown loadout") end
	build:SetActiveLoadout(loadout)
	return afterSetChange(build)
end

local function orderIndex(order, id)
	for i, v in ipairs(order) do
		if v == id then return i end
	end
end

-- params.kind as above; params.action: "new", "copy", "rename" or "delete";
-- params.id: the set to copy, rename or delete; params.title: the new name.
-- New and copied sets become the active set, as in PoB.
methods["build.manageSet"] = function(params)
	local build = currentBuild()
	local kind, action, id = params.kind, params.action, tonumber(params.id)
	local title = params.title ~= nil and tostring(params.title) or nil
	if title then title = title:gsub("^%s+", ""):gsub("%s+$", "") if title == "" then title = nil end end
	if kind == "tree" then
		local treeTab = build.treeTab
		local list = treeTab.specList
		if action == "new" then
			local spec = new("PassiveSpec"):PassiveSpec(build, latestTreeVersion)
			spec.title = title or "New Tree"
			spec:SelectClass(build.spec.curClassId)
			spec:SelectAscendClass(build.spec.curAscendClassId)
			spec:SelectSecondaryAscendClass(build.spec.curSecondaryAscendClassId)
			table.insert(list, spec)
			treeTab:SetActiveSpec(#list)
		elseif action == "copy" then
			if not (id and list[id]) then userError("Unknown tree set") end
			treeTab:CopyTree(id, title)
			treeTab:SetActiveSpec(#list)
		elseif action == "rename" then
			if not (id and list[id]) then userError("Unknown tree set") end
			if not title then userError("Give the tree set a name") end
			list[id].title = title
		elseif action == "delete" then
			if not (id and list[id]) then userError("Unknown tree set") end
			if #list <= 1 then userError("A build needs at least one passive tree") end
			table.remove(list, id)
			if id == treeTab.activeSpec then
				treeTab:SetActiveSpec(math.max(1, id - 1))
			else
				treeTab.activeSpec = isValueInArray(list, build.spec)
			end
		else
			userError("Unknown action: " .. tostring(action))
		end
		treeTab.modFlag = true
		build:SyncLoadouts()
	else
		local service, sets, order, label
		if kind == "item" then
			service = new("ItemSetService"):ItemSetService(build.itemsTab)
			sets, order, label = build.itemsTab.itemSets, build.itemsTab.itemSetOrderList, "item set"
		elseif kind == "skill" then
			service = new("SkillsSetService"):SkillsSetService(build.skillsTab)
			sets, order, label = build.skillsTab.skillSets, build.skillsTab.skillSetOrderList, "skill set"
		elseif kind == "config" then
			service = new("ConfigSetService"):ConfigSetService(build.configTab)
			sets, order, label = build.configTab.configSets, build.configTab.configSetOrderList, "config set"
		else
			userError("Unknown kind of set: " .. tostring(kind))
		end
		local Kind = kind == "skill" and "Skill" or kind == "item" and "Item" or "Config"
		if action == "new" then
			service["New" .. Kind .. "Set"](service, title or ("New " .. label:gsub("^%l", string.upper)))
		else
			if not (id and sets[id]) then userError("Unknown " .. label) end
			if action == "copy" then
				service["Copy" .. Kind .. "Set"](service, id, title)
			elseif action == "rename" then
				if not title then userError("Give the " .. label .. " a name") end
				service["Rename" .. Kind .. "Set"](service, id, title)
			elseif action == "delete" then
				if #order <= 1 then userError("A build needs at least one " .. label) end
				service["Delete" .. Kind .. "Set"](service, id, orderIndex(order, id))
			else
				userError("Unknown action: " .. tostring(action))
			end
		end
	end
	return afterSetChange(build)
end

methods["build.notes"] = function()
	return { text = currentBuild().notesTab.controls.edit.buf }
end

methods["build.setNotes"] = function(params)
	local build = currentBuild()
	build.notesTab.controls.edit:SetText(tostring(params.text or ""))
	build.modFlag = true
	return { text = build.notesTab.controls.edit.buf }
end

methods["shutdown"] = function()
	running = false
	return { }
end

-- Path of Building for Path of Exile 2 is the same program with PoE2's data; its tree versions
-- are 0_x and 1_x (PoE1's are 3_x). A few methods differ between the two (see IS_POE2).
IS_POE2 = tostring(latestTreeVersion or ""):match("^[012]_") ~= nil

send({ event = "ready", result = methods["engine.info"]() })

for line in io.lines() do
	if line ~= "" then
		local request, _, decodeError = json.decode(line)
		if not request then
			send({ id = json.null, error = { message = "Invalid JSON: " .. tostring(decodeError) } })
		else
			local handler = methods[request.method]
			if not handler then
				send({ id = request.id, error = { message = "Unknown method: " .. tostring(request.method) } })
			else
				local ok, result = xpcall(handler, function(err)
					if type(err) == "table" and err.user then
						return err.user
					end
					return debug.traceback(err)
				end, request.params or { })
				if ok then
					send({ id = request.id, result = result })
				else
					send({ id = request.id, error = { message = tostring(result) } })
				end
			end
		end
	end
	if not running then
		break
	end
end
