/*
**    GeneralsOnline Game Services - Backend Services for Command & Conquer Generals Online: Zero Hour
**    Copyright (C) 2025  GeneralsOnline Development Team
**
**    This program is free software: you can redistribute it and/or modify
**    it under the terms of the GNU Affero General Public License as
**    published by the Free Software Foundation, either version 3 of the
**    License, or (at your option) any later version.
**
**    This program is distributed in the hope that it will be useful,
**    but WITHOUT ANY WARRANTY; without even the implied warranty of
**    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
**    GNU Affero General Public License for more details.
**
**    You should have received a copy of the GNU Affero General Public License
**    along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/

using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using Sentry;
using System.Data.Common;

namespace GenOnlineService
{
	/// <summary>Sends errors to an OpenTelemetry collector, if OTEL_EXPORTER_OTLP_LOGS_ENDPOINT is set.</summary>
	public static class ErrorReports
	{
		// Never contacted: BeforeSend discards every event while there is no real Sentry project.
		private const string c_unusedDsn = "https://unused@localhost/1";

		// A lasting error is repeated, because the collector's readers may only see the last hours.
		private static readonly TimeSpan c_reportAgainAfter = TimeSpan.FromHours(6);

		private static readonly Dictionary<string, DateTime> s_reportedAt = new();

		public static void Configure(WebApplicationBuilder builder)
		{
			string? address = builder.Configuration["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"];
			if (string.IsNullOrEmpty(address))
			{
				return;
			}

			if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? endpoint)
				|| (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
			{
				Console.WriteLine("No error reports: OTEL_EXPORTER_OTLP_LOGS_ENDPOINT must be an http or https address");
				return;
			}

			SendErrors(builder.Logging, endpoint);
			if (!SentrySdk.IsEnabled)
			{
				SendCapturedExceptions(endpoint);
			}
		}

		/// <summary>Leaves out a request that cannot be read, which is no error of the server.</summary>
		public static void CaptureFromRequest(Exception exception)
		{
			bool isUnreadable = exception is KeyNotFoundException or FormatException or OverflowException
				|| exception.Source?.StartsWith("System.Text.Json") == true;
			if (!isUnreadable)
			{
				SentrySdk.CaptureException(exception);
			}
		}

		private static void SendErrors(ILoggingBuilder logging, Uri endpoint)
		{
			logging.AddOpenTelemetry(options =>
			{
				options.IncludeFormattedMessage = true;
				options.AddOtlpExporter(exporter =>
				{
					exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
					exporter.Endpoint = endpoint;
				});
			});
			logging.AddFilter<OpenTelemetryLoggerProvider>(null, LogLevel.Error);
		}

		/// <summary>The code reports its caught exceptions to Sentry only, and Sentry notices a crash.</summary>
		private static void SendCapturedExceptions(Uri endpoint)
		{
			// Separate from the app's logging, so that a failed startup is reported too.
			ILoggerFactory reports = LoggerFactory.Create(logging => SendErrors(logging, endpoint));
			ILogger logger = reports.CreateLogger(nameof(ErrorReports));

			SentrySdk.Init(options =>
			{
				options.Dsn = c_unusedDsn;
				options.SendClientReports = false;
				options.SetBeforeSend(sentryEvent =>
				{
					if (sentryEvent.Exception != null && IsDue(sentryEvent.Exception))
					{
						logger.LogError(sentryEvent.Exception, "{Message}", sentryEvent.Exception.Message);
					}
					return null;
				});
			});

			// Disposing sends what is still waiting. Added after Sentry's own handler, which reports the crash.
			AppDomain.CurrentDomain.UnhandledException += (_, _) => reports.Dispose();
			AppDomain.CurrentDomain.ProcessExit += (_, _) => reports.Dispose();
		}

		/// <summary>False for an error from the same place that was reported recently; some code runs up to 200 times a second.</summary>
		private static bool IsDue(Exception exception)
		{
			// The code tells a missing table from a duplicate entry, which fail in the same place.
			Exception cause = exception.GetBaseException();
			string? code = (cause as DbException)?.SqlState ?? (cause as HttpRequestException)?.StatusCode?.ToString();
			string error = $"{cause.GetType()} {code} {cause.StackTrace} {exception.StackTrace}";
			DateTime now = DateTime.UtcNow;
			lock (s_reportedAt)
			{
				if (s_reportedAt.TryGetValue(error, out DateTime reportedAt) && now - reportedAt < c_reportAgainAfter)
				{
					return false;
				}
				s_reportedAt[error] = now;
				return true;
			}
		}
	}
}
