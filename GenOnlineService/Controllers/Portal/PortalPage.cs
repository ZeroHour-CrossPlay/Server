/*
**    ZeroHour CrossPlay - online server
**    Copyright (C) 2026  ZeroHour CrossPlay contributors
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

using Microsoft.AspNetCore.Mvc;
using System.Net;

namespace GenOnlineService.Controllers
{
	/// <summary>The frame shared by the web pages that the server writes itself.</summary>
	public static class PortalPage
	{
		/// <param name="title">HTML, so names from players must be encoded.</param>
		public static ContentResult Render(HttpResponse response, HttpStatusCode status, string title, string body, bool wide = false)
		{
			response.Headers["Referrer-Policy"] = "same-origin";
			response.Headers["X-Content-Type-Options"] = "nosniff";
			response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";

			return new ContentResult
			{
				StatusCode = (int)status,
				ContentType = "text/html; charset=utf-8",
				Content = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">" +
					"<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta name=\"robots\" content=\"noindex\">" +
					$"<title>{title} - ZeroHour CrossPlay</title><style>{Style}</style></head>" +
					$"<body><main{(wide ? " class=\"wide\"" : "")}><p class=\"brand\">ZeroHour CrossPlay</p><h1>{title}</h1>{body}{LegalLinks}</main></body></html>"
			};
		}

		// Links to the operator's own pages, if they exist (see README).
		private static readonly string LegalLinks = BuildLegalLinks();

		private static string BuildLegalLinks()
		{
			string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
			IEnumerable<string> links = new[] { ("imprint", "Imprint"), ("privacy", "Privacy") }
				.Where(page => File.Exists(Path.Combine(root, page.Item1, "index.html")))
				.Select(page => $"<a href=\"/{page.Item1}/\">{page.Item2}</a>");
			string joined = string.Join(" · ", links);
			return joined.Length == 0 ? "" : $"<p class=\"small\">{joined}</p>";
		}

		private const string Style =
			"body{margin:0;min-height:100vh;display:grid;place-items:center;background:#14181c;color:#e4e7ea;font:17px/1.5 system-ui,sans-serif}" +
			"main{box-sizing:border-box;width:100%;max-width:30rem;padding:2rem}main.wide{max-width:64rem;align-self:start}" +
			"h1{font-size:1.6rem;margin:.2rem 0 1rem;overflow-wrap:anywhere}h2{font-size:1.2rem;margin:2rem 0 .5rem}.brand{color:#e0a43a;margin:0;font-weight:600}" +
			"button{font:inherit;font-weight:600;width:100%;padding:.8rem;border:0;border-radius:6px;background:#5865f2;color:#fff;cursor:pointer}" +
			"button:focus-visible,a:focus-visible{outline:3px solid #e0a43a;outline-offset:2px}a{color:#e0a43a}" +
			".warn{border-left:3px solid #e0a43a;padding-left:.8rem}.small{font-size:.85rem;color:#a4abb2}" +
			".scroll{overflow-x:auto}table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:.45rem .9rem .45rem 0;border-bottom:1px solid #2c343b}" +
			"th{color:#a4abb2;font-weight:500;font-size:.85rem;vertical-align:bottom}.n{text-align:right;font-variant-numeric:tabular-nums}.won{color:#7ccf8a;font-weight:600}";
	}
}
