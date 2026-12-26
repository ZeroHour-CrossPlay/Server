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
using System.Globalization;
using System.Net;
using System.Text;

namespace GenOnlineService.Controllers
{
	/// <summary>The public pages about matches: a single one, which the game opens from its score screen, and the ranking.</summary>
	[ApiController]
	public class PortalMatchController : ControllerBase
	{
		private const int RankingLength = 100;
		private const int PlayersToOpenRanking = 10;

		// Indices into the game's PlayerTemplate.ini.
		private static readonly string[] s_armies =
		{
			"Civilian", "Observer", "USA", "China", "GLA", "USA Superweapon", "USA Laser", "USA Air Force", "China Tank",
			"China Infantry", "China Nuke", "GLA Toxin", "GLA Demolition", "GLA Stealth", "Boss"
		};

		private readonly IDbContextFactory<AppDbContext> _dbFactory;

		public PortalMatchController(IDbContextFactory<AppDbContext> dbFactory)
		{
			_dbFactory = dbFactory;
		}

		[HttpGet("viewmatch")]
		public async Task<ContentResult> ViewMatch([FromQuery] long match)
		{
			await using AppDbContext db = await _dbFactory.CreateDbContextAsync();
			MatchHistoryEntry? entry = await db.MatchHistory.FirstOrDefaultAsync(m => m.MatchId == match);
			if (entry == null)
			{
				return PortalPage.Render(Response, HttpStatusCode.NotFound, "Match not found",
					"<p>There is no match with this number.</p>" + await RankingLink(db));
			}

			List<MatchdataMemberModel> members = Database.MatchHistory.MembersOf(entry);
			List<long> userIds = members.Where(m => m.user_id > 0).Select(m => m.user_id).ToList();
			var users = await db.Users.Where(u => userIds.Contains(u.ID))
				.Select(u => new { u.ID, u.EloRating, u.AiEloRating })
				.ToDictionaryAsync(u => u.ID);
			bool withAI = members.Any(m => AiMatchRating.RatingOf(m.slot_state) != null);

			var body = new StringBuilder();
			body.Append("<p>").Append(entry.Started.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture)).Append(" UTC");
			if (entry.Finished)
			{
				int minutes = Math.Max(1, (int)(entry.TimeFinished - entry.Started).TotalMinutes);
				body.Append(" · ").Append(minutes).Append(minutes == 1 ? " minute" : " minutes");
			}
			body.Append(" · $").Append(entry.StartingCash.ToString("N0", CultureInfo.InvariantCulture)).Append(" starting money");
			if (entry.LimitSuperweapons)
			{
				body.Append(" · limited superweapons");
			}
			body.Append("</p>");
			if (!entry.Finished)
			{
				body.Append("<p class=\"warn\">This match is still running.</p>");
			}
			else if (members.Any(m => m.desynced))
			{
				body.Append("<p class=\"warn\">The games ran apart in this match, so it has no result.</p>");
			}

			body.Append("<div class=\"scroll\"><table><tr><th>Player<th>Army<th class=\"n\">Team<th>Result<th class=\"n\">Units<br>built" +
				"<th class=\"n\">Units<br>destroyed<th class=\"n\">Units<br>lost<th class=\"n\">Buildings<br>built<th class=\"n\">Buildings<br>destroyed" +
				"<th class=\"n\">Buildings<br>lost<th class=\"n\">Money<br>earned<th class=\"n\">").Append(withAI ? "Rating<br>with AI" : "Rating").Append("</tr>");
			foreach (MatchdataMemberModel m in members)
			{
				bool isAI = AiMatchRating.RatingOf(m.slot_state) != null;
				// Everybody starts with buildings or units, so without any the game never reported.
				bool reported = m.buildings_built + m.units_built > 0;
				bool lost = entry.Finished && reported && !m.won && !isAI && m.side != Constants.OBSERVER_SIDE_VALUE && !m.desynced;

				body.Append("<tr><td>").Append(isAI ? AiName(m.slot_state) : WebUtility.HtmlEncode(m.display_name))
					.Append("<td>").Append(m.side >= 0 && m.side < s_armies.Length ? s_armies[m.side] : "Random")
					.Append("<td class=\"n\">").Append(m.team >= 0 ? (m.team + 1).ToString(CultureInfo.InvariantCulture) : "–")
					.Append(m.won ? "<td class=\"won\">Won" : lost ? "<td>Lost" : "<td>–");
				foreach (int value in new[] { m.units_built, m.units_killed, m.units_lost, m.buildings_built, m.buildings_killed, m.buildings_lost, m.total_money })
				{
					body.Append("<td class=\"n\">").Append(isAI || !reported ? "–" : value.ToString("N0", CultureInfo.InvariantCulture));
				}
				body.Append("<td class=\"n\">");
				body.Append(users.TryGetValue(m.user_id, out var user) ? (withAI ? user.AiEloRating : user.EloRating).ToString(CultureInfo.InvariantCulture) : "–");
				body.Append("</tr>");
			}
			body.Append("</table></div>").Append(await RankingLink(db));

			Response.Headers.CacheControl = "public, max-age=30";
			return PortalPage.Render(Response, HttpStatusCode.OK, $"{WebUtility.HtmlEncode(entry.MapName)}, match {entry.MatchId}", body.ToString(), wide: true);
		}

		[HttpGet("ranking")]
		public async Task<ContentResult> Ranking()
		{
			await using AppDbContext db = await _dbFactory.CreateDbContextAsync();
			if (!await IsRankingOpen(db))
			{
				return PortalPage.Render(Response, HttpStatusCode.NotFound, "Ranking",
					$"<p>The ranking opens once {PlayersToOpenRanking} players have played a match that counts.</p>");
			}

			var regular = await db.Users.Where(u => u.EloNumberOfMatches > 0 && !u.IsBanned)
				.OrderByDescending(u => u.EloRating).ThenBy(u => u.ID).Take(RankingLength)
				.Select(u => new { u.DisplayName, Rating = u.EloRating, Matches = u.EloNumberOfMatches }).ToListAsync();
			var withAI = await db.Users.Where(u => u.AiEloNumberOfMatches > 0 && !u.IsBanned)
				.OrderByDescending(u => u.AiEloRating).ThenBy(u => u.ID).Take(RankingLength)
				.Select(u => new { u.DisplayName, Rating = u.AiEloRating, Matches = u.AiEloNumberOfMatches }).ToListAsync();

			string body =
				"<h2>Players against players</h2>" + RankingTable(regular.Select(u => (u.DisplayName, u.Rating, u.Matches))) +
				"<h2>Matches with AI players</h2>" + RankingTable(withAI.Select(u => (u.DisplayName, u.Rating, u.Matches))) +
				"<p class=\"small\">Everybody starts at 1000. A match counts when statistics are switched on, the map comes with the game " +
				"and at least two people play. With AI players, beating stronger ones gains more.</p>";

			Response.Headers.CacheControl = "public, max-age=30";
			return PortalPage.Render(Response, HttpStatusCode.OK, "Ranking", body, wide: true);
		}

		private static async Task<bool> IsRankingOpen(AppDbContext db) =>
			await db.Users.CountAsync(u => (u.EloNumberOfMatches > 0 || u.AiEloNumberOfMatches > 0) && !u.IsBanned) >= PlayersToOpenRanking;

		private static async Task<string> RankingLink(AppDbContext db) =>
			await IsRankingOpen(db) ? "<p><a href=\"/ranking\">Ranking</a></p>" : "";

		private static string AiName(EPlayerType slot) => slot switch
		{
			EPlayerType.SLOT_EASY_AI => "Easy AI",
			EPlayerType.SLOT_MED_AI => "Medium AI",
			EPlayerType.SLOT_BRUTAL_AI => "Brutal AI",
			EPlayerType.SLOT_RUSH_AI => "Rush AI",
			// Up to 1.6.18 the game reports a Rush AI as a Maverick one.
			_ => "Maverick AI"
		};

		private static string RankingTable(IEnumerable<(string Name, int Rating, int Matches)> players)
		{
			string rows = string.Concat(players.Select((p, index) =>
				$"<tr><td class=\"n\">{index + 1}<td>{WebUtility.HtmlEncode(p.Name)}<td class=\"n\">{p.Rating}<td class=\"n\">{p.Matches}</tr>"));
			return rows.Length == 0
				? "<p>No matches yet.</p>"
				: "<div class=\"scroll\"><table><tr><th class=\"n\">Place<th>Player<th class=\"n\">Rating<th class=\"n\">Matches</tr>" + rows + "</table></div>";
		}
	}
}
