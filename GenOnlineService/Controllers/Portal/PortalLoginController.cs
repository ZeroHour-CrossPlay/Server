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
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GenOnlineService.Controllers
{
	/// <summary>
	/// The page the game opens in the browser to log a player in with Discord. The game holds a login code
	/// and polls CheckLogin with it; this controller completes that code once Discord has confirmed who the
	/// player is.
	/// </summary>
	[ApiController]
	public class PortalLoginController : ControllerBase
	{
		private const string StateCookie = "zh_login";
		private static readonly Regex s_gameCodeFormat = new Regex(@"^[A-Z0-9]{32}\z", RegexOptions.CultureInvariant);

		private static readonly HttpClient s_discord = new HttpClient(new SocketsHttpHandler
		{
			PooledConnectionLifetime = TimeSpan.FromMinutes(5)
		})
		{
			Timeout = TimeSpan.FromSeconds(10)
		};

		private readonly IDbContextFactory<AppDbContext> _dbFactory;
		private readonly ILogger<PortalLoginController> _logger;
		private readonly string? _clientId;
		private readonly string? _clientSecret;
		private readonly string _publicUrl;
		private readonly string _discordUrl;

		public PortalLoginController(IDbContextFactory<AppDbContext> dbFactory, IConfiguration config, ILogger<PortalLoginController> logger)
		{
			_dbFactory = dbFactory;
			_logger = logger;

			IConfigurationSection portal = config.GetSection("Portal");
			_clientId = portal["discord_client_id"];
			_clientSecret = portal["discord_client_secret"];
			_publicUrl = (portal["public_url"] ?? "").TrimEnd('/');
			_discordUrl = (portal["discord_url"] ?? "https://discord.com").TrimEnd('/');
		}

		private bool IsConfigured => !string.IsNullOrEmpty(_clientId) && !string.IsNullOrEmpty(_clientSecret) && _publicUrl.Length > 0;
		private string RedirectUri => _publicUrl + "/login/callback";

		[HttpGet("login")]
		public ContentResult Login([FromQuery] string? gamecode)
		{
			if (!IsConfigured)
			{
				return Page(HttpStatusCode.ServiceUnavailable, "Login is not available",
					"<p>This server has no Discord login set up yet.</p>");
			}

			if (!IsWaiting(gamecode))
			{
				return ExpiredPage();
			}

			// The button is a deliberate stop: anyone can send somebody a link that carries their own login
			// code, and finishing it would log the sender in as the person who clicked.
			return Page(HttpStatusCode.OK, "Log in to play online",
				"<p>Your game is waiting for you to log in.</p>" +
				"<form method=\"post\" action=\"/login/start\">" +
				$"<input type=\"hidden\" name=\"gamecode\" value=\"{gamecode}\">" +
				"<button type=\"submit\">Continue with Discord</button></form>" +
				"<p class=\"warn\"><strong>Did somebody send you this link?</strong> Then close this page. " +
				"Only continue if your own game opened it just now.</p>" +
				"<p class=\"small\">We store your Discord ID, your Discord name, the time of your last login " +
				"and your match results. We never see your password or your messages.</p>");
		}

		[HttpPost("login/start")]
		[Consumes("application/x-www-form-urlencoded")]
		public IActionResult Start([FromForm] string? gamecode)
		{
			// Keeps other websites from submitting the form for the visitor and so skipping the warning.
			string fetchSite = Request.Headers["Sec-Fetch-Site"].ToString();
			string origin = Request.Headers.Origin.ToString();
			bool fromOurPage = fetchSite.Length > 0
				? fetchSite == "same-origin"
				: string.Equals(origin, _publicUrl, StringComparison.OrdinalIgnoreCase);

			if (!IsConfigured || !fromOurPage || !IsWaiting(gamecode))
			{
				return ExpiredPage();
			}

			string state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
			Response.Cookies.Append(StateCookie, state + "." + gamecode, CookieSettings(PendingLoginManager.PendingLoginLifetime));

			return Redirect(_discordUrl + "/oauth2/authorize?response_type=code&scope=identify" +
				"&client_id=" + Uri.EscapeDataString(_clientId!) +
				"&redirect_uri=" + Uri.EscapeDataString(RedirectUri) +
				"&state=" + state);
		}

		[HttpGet("login/callback")]
		public async Task<ContentResult> Callback([FromQuery] string? code, [FromQuery] string? state)
		{
			string[] saved = (Request.Cookies[StateCookie] ?? "").Split('.');
			Response.Cookies.Delete(StateCookie, CookieSettings(null));

			if (!IsConfigured || saved.Length != 2 || string.IsNullOrEmpty(state) ||
				!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(saved[0]), Encoding.UTF8.GetBytes(state)) ||
				!IsWaiting(saved[1]))
			{
				return ExpiredPage();
			}

			string gameCode = saved[1];

			if (string.IsNullOrEmpty(code))
			{
				return Page(HttpStatusCode.OK, "Login cancelled",
					$"<p>You did not allow the login.</p><p><a href=\"/login/?gamecode={gameCode}\">Try again</a></p>");
			}

			try
			{
				DiscordUser? discordUser = await FetchDiscordUser(code);
				if (discordUser == null)
				{
					return Page(HttpStatusCode.BadGateway, "Discord did not confirm the login",
						$"<p><a href=\"/login/?gamecode={gameCode}\">Try again</a></p>");
				}

				await using AppDbContext db = await _dbFactory.CreateDbContextAsync();
				User user = await Database.Users.GetOrCreateDiscordUser(db, discordUser.Id, discordUser.Username, discordUser.DisplayName);

				if (user.IsBanned)
				{
					PendingLoginManager.UpdatePendingLogin(gameCode, EPendingLoginState.LoginFailed);
					return Page(HttpStatusCode.Forbidden, "This account is banned", "<p>You cannot play online with this account.</p>");
				}

				if (!PendingLoginManager.UpdatePendingLogin(gameCode, EPendingLoginState.LoginSuccess, user.ID))
				{
					return ExpiredPage();
				}

				return Page(HttpStatusCode.OK, "You are logged in",
					$"<p>Welcome, <strong>{WebUtility.HtmlEncode(user.DisplayName)}</strong>. You can close this page and return to the game.</p>");
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Discord login failed");
				return Page(HttpStatusCode.InternalServerError, "Something went wrong",
					$"<p>The login did not work.</p><p><a href=\"/login/?gamecode={gameCode}\">Try again</a></p>");
			}
		}

		/// <summary>The welcome message; the game loads it from here before anybody is logged in.</summary>
		[HttpGet("motd.txt")]
		public async Task<ContentResult> WelcomeMessage()
		{
			string text = await System.IO.File.ReadAllTextAsync(Path.Combine("data", "motd.txt"), HttpContext.RequestAborted);
			return Content(string.Format(text, WebSocketManager.GetNumberOfUsersOnline()), "text/plain; charset=utf-8");
		}

		private static bool IsWaiting(string? gameCode)
		{
			return gameCode != null && s_gameCodeFormat.IsMatch(gameCode) &&
				PendingLoginManager.GetPendingLogin(gameCode)?.state == EPendingLoginState.Waiting;
		}

		private CookieOptions CookieSettings(TimeSpan? maxAge) => new CookieOptions
		{
			HttpOnly = true,
			Secure = _publicUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase),
			// Lax, not Strict: the cookie has to come along when Discord sends the visitor back.
			SameSite = SameSiteMode.Lax,
			Path = "/login",
			MaxAge = maxAge
		};

		private sealed record DiscordUser(long Id, string Username, string? DisplayName);

		private async Task<DiscordUser?> FetchDiscordUser(string code)
		{
			using var form = new FormUrlEncodedContent(new Dictionary<string, string>
			{
				["grant_type"] = "authorization_code",
				["code"] = code,
				["redirect_uri"] = RedirectUri,
				["client_id"] = _clientId!,
				["client_secret"] = _clientSecret!
			});

			using HttpResponseMessage tokenResponse = await s_discord.PostAsync(_discordUrl + "/api/oauth2/token", form, HttpContext.RequestAborted);
			if (!tokenResponse.IsSuccessStatusCode)
			{
				_logger.LogWarning("Discord refused the login code: HTTP {Status}", (int)tokenResponse.StatusCode);
				return null;
			}

			using JsonDocument token = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());

			using var request = new HttpRequestMessage(HttpMethod.Get, _discordUrl + "/api/users/@me");
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.RootElement.GetProperty("access_token").GetString());
			using HttpResponseMessage userResponse = await s_discord.SendAsync(request, HttpContext.RequestAborted);
			if (!userResponse.IsSuccessStatusCode)
			{
				_logger.LogWarning("Discord did not return the user: HTTP {Status}", (int)userResponse.StatusCode);
				return null;
			}

			using JsonDocument user = JsonDocument.Parse(await userResponse.Content.ReadAsStringAsync());
			string? displayName = user.RootElement.TryGetProperty("global_name", out JsonElement name) ? name.GetString() : null;
			return new DiscordUser(
				long.Parse(user.RootElement.GetProperty("id").GetString()!),
				user.RootElement.GetProperty("username").GetString()!,
				displayName);
		}

		private ContentResult ExpiredPage()
		{
			return Page(HttpStatusCode.NotFound, "This login has expired",
				"<p>Go back to the game and click Online again to get a new one.</p>");
		}

		private ContentResult Page(HttpStatusCode status, string title, string body)
		{
			Response.Headers.CacheControl = "no-store";
			Response.Headers["Referrer-Policy"] = "same-origin";
			Response.Headers["X-Content-Type-Options"] = "nosniff";
			Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";

			return new ContentResult
			{
				StatusCode = (int)status,
				ContentType = "text/html; charset=utf-8",
				Content = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">" +
					"<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
					$"<title>{title} - ZeroHour CrossPlay</title><style>{Style}</style></head>" +
					$"<body><main><p class=\"brand\">ZeroHour CrossPlay</p><h1>{title}</h1>{body}{LegalLinks}</main></body></html>"
			};
		}

		// Links to the operator's own pages, if they exist (see README).
		private static readonly string LegalLinks = BuildLegalLinks();

		private static string BuildLegalLinks()
		{
			string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
			IEnumerable<string> links = new[] { ("imprint", "Imprint"), ("privacy", "Privacy") }
				.Where(page => System.IO.File.Exists(Path.Combine(root, page.Item1, "index.html")))
				.Select(page => $"<a href=\"/{page.Item1}/\">{page.Item2}</a>");
			string joined = string.Join(" · ", links);
			return joined.Length == 0 ? "" : $"<p class=\"small\">{joined}</p>";
		}

		private const string Style =
			"body{margin:0;min-height:100vh;display:grid;place-items:center;background:#14181c;color:#e4e7ea;font:17px/1.5 system-ui,sans-serif}" +
			"main{max-width:26rem;padding:2rem}h1{font-size:1.6rem;margin:.2rem 0 1rem}.brand{color:#e0a43a;margin:0;font-weight:600}" +
			"button{font:inherit;font-weight:600;width:100%;padding:.8rem;border:0;border-radius:6px;background:#5865f2;color:#fff;cursor:pointer}" +
			"button:focus-visible,a:focus-visible{outline:3px solid #e0a43a;outline-offset:2px}a{color:#e0a43a}" +
			".warn{border-left:3px solid #e0a43a;padding-left:.8rem}.small{font-size:.85rem;color:#a4abb2}";
	}
}
