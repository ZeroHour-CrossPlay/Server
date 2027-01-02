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
using OpenTelemetry.Resources;
using Sentry;

namespace GenOnlineService
{
	/// <summary>Sends errors to an OpenTelemetry collector, if OTEL_EXPORTER_OTLP_LOGS_ENDPOINT is set.</summary>
	public static class ErrorReports
	{
		// Never contacted: BeforeSend discards every event while there is no real Sentry project.
		private const string c_unusedDsn = "https://unused@localhost/1";

		private static ILogger? s_logger;

		public static void Configure(WebApplicationBuilder builder)
		{
			string? endpoint = builder.Configuration["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"];
			if (string.IsNullOrEmpty(endpoint))
			{
				return;
			}

			builder.Logging.AddOpenTelemetry(options =>
			{
				options.IncludeFormattedMessage = true;
				options.SetResourceBuilder(ResourceBuilder.CreateDefault());
				options.AddOtlpExporter(exporter =>
				{
					exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
					exporter.Endpoint = new Uri(endpoint);
				});
			});
			builder.Logging.AddFilter<OpenTelemetryLoggerProvider>(null, LogLevel.Error);

			// The code reports its caught exceptions to Sentry only. This passes them on to the log as well.
			if (!SentrySdk.IsEnabled)
			{
				SentrySdk.Init(options =>
				{
					options.Dsn = c_unusedDsn;
					options.SetBeforeSend(sentryEvent =>
					{
						if (sentryEvent.Exception != null)
						{
							s_logger?.LogError(sentryEvent.Exception, "{Message}", sentryEvent.Exception.Message);
						}
						return null;
					});
				});
			}
		}

		public static void Start(WebApplication app)
		{
			s_logger = app.Logger;
		}
	}
}
