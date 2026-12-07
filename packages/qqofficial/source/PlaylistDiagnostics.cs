// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;
using System.Net;
using Newtonsoft.Json;

namespace ChillQQMusicPlaylist
{
    internal enum PlaylistFailure
    {
        QQ_INPUT, QQ_AUTH, QQ_UNAVAILABLE, QQ_PAGE_REPEAT, QQ_PAGE_CHANGED, QQ_PAGE_INCOMPLETE, QQ_PAGE_LIMIT
    }

    internal static class PlaylistDiagnostics
    {
        // Carry the cause separately from the localized panel message and preserve exception types.
        static readonly object CauseKey = new object();

        internal static T Mark<T>(T error, PlaylistFailure reason) where T : Exception
        {
            error.Data[CauseKey] = reason;
            return error;
        }

        internal static IOException HttpError(HttpStatusCode status, string panelMessage)
        {
            var error = new IOException(panelMessage);
            error.Data[CauseKey] = status;
            return error;
        }

        internal static string LogLine(Exception error)
        {
            if (error is OperationCanceledException) return null;
            object cause = error.Data[CauseKey];
            string code;
            if (cause is PlaylistFailure)
                code = ((PlaylistFailure)cause).ToString();
            else if (cause is HttpStatusCode)
            {
                int status = (int)(HttpStatusCode)cause;
                code = status >= 300 && status <= 599 ? "QQ_HTTP_" + status.ToString(CultureInfo.InvariantCulture) : "QQ_RESPONSE";
            }
            else if (error is InvalidDataException || error is JsonException || error is FormatException ||
                     error is InvalidCastException || error is OverflowException) code = "QQ_RESPONSE";
            else if (error is IOException || error is WebException) code = "QQ_NETWORK";
            else code = "QQ_OTHER";
            return "stage=歌单 code=" + code;
        }
    }
}
