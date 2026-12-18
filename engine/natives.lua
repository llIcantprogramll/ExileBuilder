-- ExileBuilder natives
--
-- Real implementations of the SimpleGraphic functions that PoB's headless stubs
-- leave empty but its calculations depend on. Without Inflate, PoB can't load
-- timeless jewel data ("Missing LUT"), so builds with timeless jewels would get
-- different numbers than in the PoB app.
--
-- Uses LuaJIT's FFI with the zlib library PoB ships (runtime/zlib1.dll on
-- Windows) or the system zlib elsewhere. Load this after _SimpleGraphic.def.lua.

---@diagnostic disable: lowercase-global

local ffi = require("ffi")

ffi.cdef[[
typedef struct exilebuilder_z_stream {
	const unsigned char *next_in;
	unsigned int avail_in;
	unsigned long total_in;
	unsigned char *next_out;
	unsigned int avail_out;
	unsigned long total_out;
	const char *msg;
	void *state;
	void *zalloc;
	void *zfree;
	void *opaque;
	int data_type;
	unsigned long adler;
	unsigned long reserved;
} exilebuilder_z_stream;
const char *zlibVersion(void);
int inflateInit2_(exilebuilder_z_stream *strm, int windowBits, const char *version, int stream_size);
int inflate(exilebuilder_z_stream *strm, int flush);
int inflateEnd(exilebuilder_z_stream *strm);
int deflateInit2_(exilebuilder_z_stream *strm, int level, int method, int windowBits, int memLevel, int strategy, const char *version, int stream_size);
int deflate(exilebuilder_z_stream *strm, int flush);
int deflateEnd(exilebuilder_z_stream *strm);
]]

local Z_NO_FLUSH, Z_FINISH = 0, 4
local Z_OK, Z_STREAM_END, Z_BUF_ERROR = 0, 1, -5
local CHUNK = 1024 * 1024

local function loadZlib()
	local runtime = EXILEBUILDER_POB_RUNTIME or "../runtime"
	local candidates = ffi.os == "Windows"
		and { runtime .. "/zlib1.dll", "zlib1" }
		or { "z", "libz.so.1" }
	local lastError
	for _, name in ipairs(candidates) do
		local ok, lib = pcall(ffi.load, name)
		if ok then
			return lib
		end
		lastError = lib
	end
	error("ExileBuilder: couldn't load zlib: " .. tostring(lastError))
end

local zlib = loadZlib()
local streamSize = ffi.sizeof("exilebuilder_z_stream")

local function run(stream, step, input, finish)
	local inputBuffer = ffi.new("unsigned char[?]", #input)
	ffi.copy(inputBuffer, input, #input)
	stream.next_in = inputBuffer
	stream.avail_in = #input

	local output = ffi.new("unsigned char[?]", CHUNK)
	local parts = { }
	while true do
		stream.next_out = output
		stream.avail_out = CHUNK
		local status = step(stream, finish)
		local produced = CHUNK - stream.avail_out
		if produced > 0 then
			parts[#parts + 1] = ffi.string(output, produced)
		end
		if status == Z_STREAM_END then
			return table.concat(parts)
		elseif status == Z_BUF_ERROR and stream.avail_in == 0 and produced == 0 then
			return nil, "truncated data"
		elseif status ~= Z_OK and status ~= Z_BUF_ERROR then
			return nil, stream.msg ~= nil and ffi.string(stream.msg) or ("zlib error " .. status)
		end
	end
end

---@param data string DEFLATE data with a ZLib or Gzip header (detected automatically)
---@return string? data
---@return string? errMsg
function Inflate(data)
	if type(data) ~= "string" or data == "" then
		return nil, "no data"
	end
	local stream = ffi.new("exilebuilder_z_stream")
	-- 15 + 32: maximum window, detect zlib or gzip header
	if zlib.inflateInit2_(stream, 15 + 32, zlib.zlibVersion(), streamSize) ~= Z_OK then
		return nil, "inflateInit failed"
	end
	local result, err = run(stream, zlib.inflate, data, Z_NO_FLUSH)
	zlib.inflateEnd(stream)
	return result, err
end

---@param data string
---@param isGzip boolean? use a Gzip header instead of ZLib
---@return string? compressedData
---@return string? errMsg
function Deflate(data, isGzip)
	if type(data) ~= "string" then
		return nil, "no data"
	end
	local stream = ffi.new("exilebuilder_z_stream")
	-- level 9, method DEFLATED (8), window 15 (+16 for gzip), memLevel 8, default strategy
	if zlib.deflateInit2_(stream, 9, 8, isGzip and 31 or 15, 8, 0, zlib.zlibVersion(), streamSize) ~= Z_OK then
		return nil, "deflateInit failed"
	end
	local result, err = run(stream, zlib.deflate, data, Z_FINISH)
	zlib.deflateEnd(stream)
	return result, err
end
