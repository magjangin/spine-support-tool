using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SpineSupportTool.Services;

/// <summary>
/// Windows 파일/폴더명 안전화 헬퍼 (예약 장치명, 경로 탈출 문자, 끝 점/공백 방어).
/// </summary>
internal static class PathSafety
{
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly HashSet<char> InvalidChars =
        Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\' }).ToHashSet();

    /// <summary>Windows 예약 장치명(확장자 앞 이름 기준)인지 판별한다.</summary>
    public static bool IsReservedDeviceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var trimmed = name.Trim().TrimEnd(' ', '.');
        if (trimmed.Length == 0) return false;

        var dotIdx = trimmed.IndexOf('.');
        var stem = dotIdx >= 0 ? trimmed[..dotIdx] : trimmed;
        return ReservedDeviceNames.Contains(stem);
    }

    /// <summary>단일 파일/폴더 이름으로 안전하게 정규화한다. 정상 이름은 그대로 유지된다.</summary>
    public static string SanitizeFileName(string? rawName, string fallback = "unnamed")
    {
        var candidate = SanitizeCore(rawName);
        if (candidate.Length == 0)
        {
            candidate = SanitizeCore(fallback);
        }
        return candidate.Length == 0 ? "unnamed" : candidate;
    }

    private static string SanitizeCore(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var trimmed = raw.Trim();
        var chars = trimmed.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (InvalidChars.Contains(chars[i])) chars[i] = '_';
        }

        var cleaned = new string(chars).TrimEnd(' ', '.');
        if (cleaned.Length == 0 || cleaned is "." or "..") return string.Empty;
        if (IsReservedDeviceName(cleaned)) cleaned = "_" + cleaned;
        return cleaned;
    }
}
