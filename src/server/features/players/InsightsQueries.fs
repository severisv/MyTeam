namespace MyTeam.Players

open System
open System.Linq
open MyTeam
open MyTeam.Models.Enums
open MyTeam.Stats
open Shared.Domain
open Shared.Domain.Members
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Caching.Memory
open Giraffe

type PlayerRelationshipStat =
    { PlayerId: Guid
      PlayerName: string
      PlayerUrlName: string
      Games: int
      Wins: int option
      WinRate: float option
      Assists: int option }

type PlayerRelationships =
    { MostPlayedWith: PlayerRelationshipStat list
      HighestWinrate: PlayerRelationshipStat list
      LowestWinrate: PlayerRelationshipStat list
      MostAssistsTo: PlayerRelationshipStat list
      MostAssistsFrom: PlayerRelationshipStat list
      BestFriends: PlayerRelationshipStat list }

type TeamInsights =
    { TeamId: Guid
      TeamName: string
      Games: int
      Wins: int
      WinRate: float
      CleanSheets: int
      GoalsPerGame: float
      AssistsPerGame: float
      AvgGoalsFor: float
      AvgGoalsAgainst: float
      Relationships: PlayerRelationships option }

type Game =
    { Id: Guid
      TeamId: Guid
      IsHomeTeam: bool
      HomeScore: Nullable<int>
      AwayScore: Nullable<int> }

type Goal =
    { GameId: Guid
      PlayerId: Nullable<Guid>
      AssistedById: Nullable<Guid> }

/// Everything the insights pages are built from, for the whole club
type MatchData =
    { Members: Member list
      /// Past matches each player was selected for. Friendlies are left out
      GamesByPlayer: Map<Guid, Game list>
      PlayersByGame: Map<Guid, Guid list>
      GoalsByGame: Map<Guid, Goal list> }

module MatchData =

    // The insights pages link to each other, so a crawler can request hundreds of them in a few seconds.
    // Loading the whole club once keeps that from reaching the database.
    // Edits show up when the entry expires, as clearing a memory cache only reaches one Cloud Run instance.
    let private lifetime = TimeSpan.FromMinutes 10.0

    let private gate = obj ()

    let private load (db: Database) (club: Club) : MatchData =
        let (ClubId clubId) = club.Id
        let teamIds = club.Teams |> List.map (fun t -> t.Id)
        let treningskamp = Nullable <| int Models.Enums.GameType.Treningskamp
        let now = DateTime.Now

        let members =
            db.Members.Where(fun m -> m.ClubId = clubId)
            |> MyTeam.Common.Features.Members.selectMembers
            |> Seq.toList

        let attendances =
            query {
                for ea in db.EventAttendances do
                    where (
                        teamIds.Contains(ea.Event.TeamId.Value)
                        && ea.Event.GameType <> treningskamp
                        && ea.Event.DateTime < now
                        && ea.IsSelected
                    )

                    select (ea.MemberId, ea.EventId, ea.Event.TeamId.Value, ea.Event.IsHomeTeam, ea.Event.HomeScore, ea.Event.AwayScore)
            }
            |> Seq.toList
            |> List.map (fun (memberId, gameId, teamId, isHomeTeam, homeScore, awayScore) ->
                memberId,
                { Id = gameId
                  TeamId = teamId
                  IsHomeTeam = isHomeTeam
                  HomeScore = homeScore
                  AwayScore = awayScore })

        let goals =
            query {
                for ge in db.GameEvents do
                    where (
                        teamIds.Contains(ge.Game.TeamId.Value)
                        && ge.Game.DateTime < now
                        && ge.Type = GameEventType.Goal
                    )

                    select (ge.GameId, ge.PlayerId, ge.AssistedById)
            }
            |> Seq.toList
            |> List.map (fun (gameId, playerId, assistedById) ->
                { GameId = gameId
                  PlayerId = playerId
                  AssistedById = assistedById })

        { Members = members
          GamesByPlayer =
            attendances
            |> List.groupBy fst
            |> List.map (fun (memberId, rows) -> memberId, List.map snd rows)
            |> Map.ofList
          PlayersByGame =
            attendances
            |> List.groupBy (fun (_, game) -> game.Id)
            |> List.map (fun (gameId, rows) -> gameId, List.map fst rows)
            |> Map.ofList
          GoalsByGame =
            goals
            |> List.groupBy (fun goal -> goal.GameId)
            |> Map.ofList }

    let get (ctx: HttpContext) (club: Club) : MatchData =
        let cache = ctx.GetService<IMemoryCache>()
        let (ClubId clubId) = club.Id
        let key = sprintf "match-data-%O" clubId

        match cache.TryGetValue<MatchData> key with
        | true, data -> data
        | _ ->
            // One load at a time, so a burst of requests on an empty cache doesn't all hit the database
            lock gate (fun () ->
                match cache.TryGetValue<MatchData> key with
                | true, data -> data
                | _ -> cache.Set(key, load ctx.Database club, lifetime))

    let findIn (map: Map<Guid, 'a list>) key =
        map |> Map.tryFind key |> Option.defaultValue []

module InsightsQueries =

    let private getPlayerRelationships (data: MatchData) (playerId: Guid) (playerGames: Game list) : PlayerRelationships option =

        let gameIds =
            playerGames
            |> List.map (fun game -> game.Id)
            |> List.distinct

        if gameIds.IsEmpty then
            None
        else
            // Get all teammates who played in the same games
            let gamesWithTeammates =
                playerGames
                |> List.distinct
                |> List.collect (fun game ->
                    MatchData.findIn data.PlayersByGame game.Id
                    |> List.filter (fun memberId -> memberId <> playerId)
                    |> List.map (fun memberId -> (game.Id, memberId, game.IsHomeTeam, game.HomeScore, game.AwayScore)))

            // Group by game to get teammate list per game with win status
            let gameTeammatesMap =
                gamesWithTeammates
                |> List.groupBy (fun (gameId, _, _, _, _) -> gameId)
                |> List.map (fun (gameId, teammates) ->
                    let (_, _, isHomeTeam, homeScore, awayScore) = teammates |> List.head

                    let isWin =
                        if isHomeTeam then
                            homeScore.Value > awayScore.Value
                        else
                            awayScore.Value > homeScore.Value

                    (gameId, isWin))
                |> Map.ofList

            // Calculate statistics for each teammate (work with IDs only)
            let teammateStats =
                gamesWithTeammates
                |> List.groupBy (fun (_, memberId, _, _, _) -> memberId)
                |> List.map (fun (memberId, games) ->
                    let gamesWithTeammate =
                        games
                        |> List.map (fun (gameId, _, _, _, _) -> gameId)
                        |> List.distinct

                    let wins =
                        gamesWithTeammate
                        |> List.filter (fun gameId ->
                            match gameTeammatesMap.TryFind gameId with
                            | Some isWin -> isWin
                            | None -> false)
                        |> List.length

                    let totalGames = gamesWithTeammate.Length

                    let winRate =
                        if totalGames > 0 then
                            (float wins / float totalGames) * 100.0
                        else
                            0.0

                    (memberId, totalGames, wins, winRate))

            // Most played with (top 5 IDs)
            let mostPlayedWithIds =
                teammateStats
                |> List.sortByDescending (fun (_, games, _, _) -> games)
                |> List.take (min 5 teammateStats.Length)
                |> List.map (fun (memberId, games, wins, winRate) -> (memberId, games, Some wins, Some winRate, None))

            // Highest winrate (min 5 games, top 5 IDs)
            let highestWinrateIds =
                teammateStats
                |> List.filter (fun (_, games, _, _) -> games >= 5)
                |> List.sortByDescending (fun (_, _, _, winRate) -> winRate)
                |> List.take (
                    min
                        5
                        (teammateStats
                         |> List.filter (fun (_, games, _, _) -> games >= 5)
                         |> List.length)
                )
                |> List.map (fun (memberId, games, wins, winRate) -> (memberId, games, Some wins, Some winRate, None))

            // Lowest winrate (min 5 games, top 5 IDs)
            let lowestWinrateIds =
                teammateStats
                |> List.filter (fun (_, games, _, _) -> games >= 5)
                |> List.sortBy (fun (_, _, _, winRate) -> winRate)
                |> List.take (
                    min
                        5
                        (teammateStats
                         |> List.filter (fun (_, games, _, _) -> games >= 5)
                         |> List.length)
                )
                |> List.map (fun (memberId, games, wins, winRate) -> (memberId, games, Some wins, Some winRate, None))

            // Get assist relationships (only IDs)
            let goalEventsWithIds =
                gameIds
                |> List.collect (MatchData.findIn data.GoalsByGame)
                |> List.filter (fun goal ->
                    goal.PlayerId = Nullable playerId
                    || goal.AssistedById = Nullable playerId)
                |> List.map (fun goal -> (goal.PlayerId, goal.AssistedById))

            // Build assist data with IDs only
            let assistsToData =
                goalEventsWithIds
                |> List.filter (fun (scorerId, assisterId) ->
                    assisterId = Nullable playerId
                    && scorerId.HasValue)
                |> List.groupBy (fun (scorerId, _) -> scorerId.Value)
                |> List.map (fun (scorerId, goals) -> (scorerId, goals |> List.length))

            let assistsFromData =
                goalEventsWithIds
                |> List.filter (fun (scorerId, assisterId) ->
                    scorerId = Nullable playerId
                    && assisterId.HasValue)
                |> List.groupBy (fun (_, assisterId) -> assisterId.Value)
                |> List.map (fun (assisterId, goals) -> (assisterId, goals |> List.length))

            // Most assists to (top 5 IDs)
            let mostAssistsToIds =
                assistsToData
                |> List.sortByDescending snd
                |> List.take (min 5 assistsToData.Length)
                |> List.map (fun (memberId, count) -> (memberId, 0, None, None, Some count))

            // Most assists from (top 5 IDs)
            let mostAssistsFromIds =
                assistsFromData
                |> List.sortByDescending snd
                |> List.take (min 5 assistsFromData.Length)
                |> List.map (fun (memberId, count) -> (memberId, 0, None, None, Some count))

            // Best friends (combined assists to + from, top 5 IDs)
            let assistsToMap = assistsToData |> Map.ofList
            let assistsFromMap = assistsFromData |> Map.ofList

            let allAssistPlayerIds =
                [ assistsToData |> List.map fst
                  assistsFromData |> List.map fst ]
                |> List.concat
                |> List.distinct

            let bestFriendsIds =
                allAssistPlayerIds
                |> List.map (fun playerId ->
                    let assistsTo =
                        assistsToMap
                        |> Map.tryFind playerId
                        |> Option.defaultValue 0

                    let assistsFrom =
                        assistsFromMap
                        |> Map.tryFind playerId
                        |> Option.defaultValue 0

                    let totalAssists = assistsTo + assistsFrom
                    (playerId, totalAssists))
                |> List.sortByDescending snd
                |> List.take (min 5 allAssistPlayerIds.Length)
                |> List.map (fun (memberId, count) -> (memberId, 0, None, None, Some count))

            // Collect all unique player IDs that we need names for
            let allNeededPlayerIds =
                [ mostPlayedWithIds
                  |> List.map (fun (id, _, _, _, _) -> id)
                  highestWinrateIds
                  |> List.map (fun (id, _, _, _, _) -> id)
                  lowestWinrateIds
                  |> List.map (fun (id, _, _, _, _) -> id)
                  mostAssistsToIds
                  |> List.map (fun (id, _, _, _, _) -> id)
                  mostAssistsFromIds
                  |> List.map (fun (id, _, _, _, _) -> id)
                  bestFriendsIds
                  |> List.map (fun (id, _, _, _, _) -> id) ]
                |> List.concat
                |> List.distinct

            let playerNames =
                data.Members
                |> List.map (fun m -> (m.Id, (sprintf "%s %s" m.FirstName m.LastName, m.UrlName)))
                |> Map.ofList

            // Helper to convert ID data to PlayerRelationshipStat
            let toStat (memberId, games, wins, winRate, assists) =
                let (name, urlName) =
                    playerNames
                    |> Map.tryFind memberId
                    |> Option.defaultValue ("Unknown", "")

                { PlayerId = memberId
                  PlayerName = name
                  PlayerUrlName = urlName
                  Games = games
                  Wins = wins
                  WinRate = winRate
                  Assists = assists }

            Some
                { MostPlayedWith = mostPlayedWithIds |> List.map toStat
                  HighestWinrate = highestWinrateIds |> List.map toStat
                  LowestWinrate = lowestWinrateIds |> List.map toStat
                  MostAssistsTo = mostAssistsToIds |> List.map toStat
                  MostAssistsFrom = mostAssistsFromIds |> List.map toStat
                  BestFriends = bestFriendsIds |> List.map toStat }

    let get (data: MatchData) (playerId: Guid) (selectedTeam: MyTeam.Stats.SelectedTeam) : TeamInsights option =

        let teamIds =
            match selectedTeam with
            | MyTeam.Stats.Team t -> [ t.Id ]
            | MyTeam.Stats.Seven teams -> teams |> List.map (fun t -> t.Id)
            | MyTeam.Stats.Elleven teams -> teams |> List.map (fun t -> t.Id)

        // Get all games where player participated
        let playerGames =
            MatchData.findIn data.GamesByPlayer playerId
            |> List.filter (fun game ->
                List.contains game.TeamId teamIds
                && game.HomeScore.HasValue
                && game.AwayScore.HasValue)

        if playerGames.IsEmpty then
            None
        else
            // Get goals from the player's games
            let goals =
                playerGames
                |> List.map (fun game -> game.Id)
                |> List.distinct
                |> List.collect (MatchData.findIn data.GoalsByGame)

            let playerGoals =
                goals
                |> List.filter (fun goal -> goal.PlayerId = Nullable playerId)
                |> List.length

            let playerAssists =
                goals
                |> List.filter (fun goal -> goal.AssistedById = Nullable playerId)
                |> List.length

            // Calculate wins
            let wins =
                playerGames
                |> List.filter (fun game ->
                    if game.IsHomeTeam then
                        game.HomeScore.Value > game.AwayScore.Value
                    else
                        game.AwayScore.Value > game.HomeScore.Value)
                |> List.length

            // Calculate clean sheets
            let cleanSheets =
                playerGames
                |> List.filter (fun game ->
                    if game.IsHomeTeam then
                        game.AwayScore.Value = 0
                    else
                        game.HomeScore.Value = 0)
                |> List.length

            // Calculate average scorelines
            let goalsFor =
                playerGames
                |> List.map (fun game ->
                    if game.IsHomeTeam then
                        float game.HomeScore.Value
                    else
                        float game.AwayScore.Value)
                |> List.sum

            let goalsAgainst =
                playerGames
                |> List.map (fun game ->
                    if game.IsHomeTeam then
                        float game.AwayScore.Value
                    else
                        float game.HomeScore.Value)
                |> List.sum

            let gamesCount = float playerGames.Length

            let teamName =
                match selectedTeam with
                | MyTeam.Stats.Team t -> t.ShortName
                | MyTeam.Stats.Seven _ -> "Samlet 7'er"
                | MyTeam.Stats.Elleven _ -> "Samlet 11'er"

            let teamId =
                match selectedTeam with
                | MyTeam.Stats.Team t -> t.Id
                | MyTeam.Stats.Seven teams -> teams |> List.head |> (fun t -> t.Id)
                | MyTeam.Stats.Elleven teams -> teams |> List.head |> (fun t -> t.Id)

            // Get player relationships
            let relationships = getPlayerRelationships data playerId playerGames

            Some
                { TeamId = teamId
                  TeamName = teamName
                  Games = playerGames.Length
                  Wins = wins
                  WinRate =
                    if gamesCount > 0.0 then
                        (float wins / gamesCount) * 100.0
                    else
                        0.0
                  CleanSheets = cleanSheets
                  GoalsPerGame =
                    if gamesCount > 0.0 then
                        float playerGoals / gamesCount
                    else
                        0.0
                  AssistsPerGame =
                    if gamesCount > 0.0 then
                        float playerAssists / gamesCount
                    else
                        0.0
                  AvgGoalsFor =
                    if gamesCount > 0.0 then
                        goalsFor / gamesCount
                    else
                        0.0
                  AvgGoalsAgainst =
                    if gamesCount > 0.0 then
                        goalsAgainst / gamesCount
                    else
                        0.0
                  Relationships = relationships }
