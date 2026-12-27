using System;
using System.Threading;
using CasualtiesTogetherUtils;
using HarmonyLib;

namespace KrokV5Optimization;

/// <summary>
/// Util.Decompress built a new GZipStream per packet and pinned the same native callback.
/// reuse one gzip inflater. a payload that is not gzip is refused.
/// </summary>
[HarmonyPatch(typeof(Util), nameof(Util.Decompress))]
internal static class FixUtilDecompress
{
	internal static long Hits;

	// this file's counters on the 10s report.
	internal static string Evidence() => "gunzip=" + Hits;

	static bool Prefix(byte[] compressed_data, ref byte[] __result) => !Try(compressed_data, out __result);

	internal static bool Try(byte[] compressed, out byte[] result)
	{
		result = null;
		if (!CompressPool.On || compressed == null || CompressPool.GzipBusy || !Monitor.TryEnter(CompressPool.GzipGate))
			return false;
		try
		{
			if (CompressPool.GzipBusy)
				return false;
			CompressPool.GzipBusy = true;
			try
			{
				if (!ResettableDeflate.TryInflateGzip(compressed, CompressPool.GzipDecOut))
				{
					CompressPool.InflateDecline++;
					throw new System.IO.InvalidDataException("Invalid or oversized compressed payload.");
				}
				result = CompressPool.CopyExact(CompressPool.GzipDecOut);
				Hits++;
				return true;
			}
			finally
			{
				CompressPool.GzipBusy = false;
				var buffer = CompressPool.GzipDecOut;
				if (buffer.Capacity > 1024 * 1024) {
					buffer.SetLength(0);
					buffer.Capacity = 4096;
				}
			}
		}
		finally
		{
			Monitor.Exit(CompressPool.GzipGate);
		}
	}
}
