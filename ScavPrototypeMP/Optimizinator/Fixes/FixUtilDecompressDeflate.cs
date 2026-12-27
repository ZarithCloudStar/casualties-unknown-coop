using System;
using System.Threading;
using CasualtiesTogetherUtils;
using HarmonyLib;

namespace KrokV5Optimization;

/// <summary>
/// Util.DecompressDeflate built a new DeflateStream per packet.
/// reuse one raw inflater. a payload that is not raw deflate is refused.
/// </summary>
[HarmonyPatch(typeof(Util), nameof(Util.DecompressDeflate))]
internal static class FixUtilDecompressDeflate
{
	internal static long Hits;

	// this file's counters on the 10s report.
	internal static string Evidence() => "inflate=" + Hits + " inflateDecline=" + CompressPool.InflateDecline;

	static bool Prefix(byte[] compressed_data, ref byte[] __result) => !Try(compressed_data, out __result);

	internal static bool Try(byte[] compressed, out byte[] result)
	{
		result = null;
		if (!CompressPool.On || compressed == null || CompressPool.DeflateBusy || !Monitor.TryEnter(CompressPool.DeflateGate))
			return false;
		try
		{
			if (CompressPool.DeflateBusy)
				return false;
			CompressPool.DeflateBusy = true;
			try
			{
				if (!ResettableDeflate.TryInflateRaw(compressed, CompressPool.DeflateDecOut))
				{
					CompressPool.InflateDecline++;
					throw new System.IO.InvalidDataException("Invalid or oversized compressed payload.");
				}
				result = CompressPool.CopyExact(CompressPool.DeflateDecOut);
				Hits++;
				return true;
			}
			finally
			{
				CompressPool.DeflateBusy = false;
				var buffer = CompressPool.DeflateDecOut;
				if (buffer.Capacity > 1024 * 1024) {
					buffer.SetLength(0);
					buffer.Capacity = 4096;
				}
			}
		}
		finally
		{
			Monitor.Exit(CompressPool.DeflateGate);
		}
	}
}
