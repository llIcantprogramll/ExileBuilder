-- ExileBuilder reference runner
--
-- Loads builds through PoB's own, unmodified HeadlessWrapper.lua (the harness
-- PoB uses for its test suite) and prints each build's output values as one
-- JSON line. ExileBuilder's regression check compares these with what bridge.lua
-- returns, to prove the bridge doesn't change any of PoB's numbers.
--
-- Globals set by the ExileBuilder engine host:
--   EXILEBUILDER_POB_RUNTIME     path to PoB's runtime folder
--   EXILEBUILDER_LUA_CPATH       optional extra package.cpath entries
--   EXILEBUILDER_REFERENCE_LIST  text file listing build XML files, one per line

---@diagnostic disable: lowercase-global

local protocolOut = io.stdout
local logOut = io.stderr
print = function(...)
	local parts = { }
	for i = 1, select("#", ...) do
		parts[#parts + 1] = tostring(select(i, ...))
	end
	logOut:write(table.concat(parts, "\t"), "\n")
end

local runtimePath = EXILEBUILDER_POB_RUNTIME or "../runtime"
package.path = runtimePath .. "/lua/?.lua;" .. runtimePath .. "/lua/?/init.lua;" .. package.path
package.cpath = (EXILEBUILDER_LUA_CPATH or "") .. ";" .. runtimePath .. "/?.dll;" .. package.cpath
arg = { }

-- PoB's harness defines empty stubs for SimpleGraphic's native functions; the
-- PoB app has real ones. Supply the ones the calculations need, exactly as the
-- bridge does, so both runs match what the PoB app computes.
local scriptDir = debug.getinfo(1, "S").source:match("^@(.*[/\\])") or "./"
dofile("HeadlessWrapper.lua")
dofile(scriptDir .. "natives.lua")

local json = require("dkjson")

local function clean(value)
	if type(value) == "number" then
		if value ~= value then return "NaN" end
		if value == math.huge then return "Infinity" end
		if value == -math.huge then return "-Infinity" end
		return value
	elseif type(value) == "string" or type(value) == "boolean" then
		return value
	end
	return nil
end

local listFile = assert(io.open(assert(EXILEBUILDER_REFERENCE_LIST, "EXILEBUILDER_REFERENCE_LIST is required"), "rb"))
local paths = { }
for line in listFile:lines() do
	line = line:gsub("\r$", "")
	if line ~= "" then
		paths[#paths + 1] = line
	end
end
listFile:close()

for _, path in ipairs(paths) do
	local file = assert(io.open(path, "rb"))
	local xml = file:read("*a")
	file:close()
	local ok, err = pcall(loadBuildFromXML, xml, path)
	local mainOutput = ok and build and build.calcsTab and build.calcsTab.mainOutput
	if mainOutput then
		local output = { }
		for key, value in pairs(mainOutput) do
			output[key] = clean(value)
		end
		protocolOut:write(json.encode({ file = path, output = output }), "\n")
	else
		local message = err or (__mainObject__ and __mainObject__.promptMsg) or "PoB could not load this build"
		protocolOut:write(json.encode({ file = path, error = tostring(message) }), "\n")
		-- Get PoB out of its error state before the next build.
		__mainObject__.promptMsg = nil
	end
	protocolOut:flush()
end
