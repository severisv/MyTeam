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

/// Results in the games a player and a teammate were both selected for
type Teammate =
    { Name: string
      UrlName: string
      Games: int
      WinRate: float }

/// Goals where one of the two scored and the other had the assist
type GoalPartner =
    { Name: string
      UrlName: string
      AssistsTo: int
      AssistsFrom: int }
    member p.Goals = p.AssistsTo + p.AssistsFrom

type PlayerInsights =
    { Games: int
      Wins: int
      Draws: int
      Losses: int
      WinRate: float
      CleanSheets: int
      Goals: int
      Assists: int
      GoalsPerGame: float
      AssistsPerGame: float
      AvgGoalsFor: float
      AvgGoalsAgainst: float
      MostPlayedWith: Teammate list
      MostGoalsWith: GoalPartner list
      HighestWinRate: Teammate list
      LowestWinRate: Teammate list
      /// Games together needed to be on the win rate lists
      MinGamesTogether: int }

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
        let kamp = int Models.Enums.EventType.Kamp
        let now = DateTime.Now

        let members =
            db.Members.Where(fun m -> m.ClubId = clubId)
            |> MyTeam.Common.Features.Members.selectMembers
            |> Seq.toList

        // Loaded on their own, so the scores aren't repeated for every player in every game
        let games =
            query {
                for game in db.Games do
                    where (
                        teamIds.Contains(game.TeamId.Value)
                        && game.GameType <> treningskamp
                        && game.DateTime < now
                    )

                    select (game.Id, game.TeamId.Value, game.IsHomeTeam, game.HomeScore, game.AwayScore)
            }
            |> Seq.toList
            |> List.map (fun (id, teamId, isHomeTeam, homeScore, awayScore) ->
                id,
                { Id = id
                  TeamId = teamId
                  IsHomeTeam = isHomeTeam
                  HomeScore = homeScore
                  AwayScore = awayScore })
            |> Map.ofList

        let attendances =
            query {
                for ea in db.EventAttendances do
                    where (
                        ea.IsSelected
                        && ea.Event.Type = kamp
                        && teamIds.Contains(ea.Event.TeamId.Value)
                        && ea.Event.GameType <> treningskamp
                        && ea.Event.DateTime < now
                    )

                    select (ea.MemberId, ea.EventId)
            }
            |> Seq.toList
            |> List.distinct
            |> List.choose (fun (memberId, gameId) ->
                games
                |> Map.tryFind gameId
                |> Option.map (fun game -> memberId, game))

        let goals =
            query {
                for ge in db.GameEvents do
                    where (
                        ge.Type = GameEventType.Goal
                        && teamIds.Contains(ge.Game.TeamId.Value)
                        && ge.Game.GameType <> treningskamp
                        && ge.Game.DateTime < now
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

    let private percentage count total = float count / float total * 100.0

    /// Goals for and against, for games with a registered result
    let private score (game: Game) =
        match Option.fromNullable game.HomeScore, Option.fromNullable game.AwayScore with
        | Some home, Some away when game.IsHomeTeam -> Some(home, away)
        | Some home, Some away -> Some(away, home)
        | _ -> None

    let get (data: MatchData) (playerId: Guid) (selectedTeam: SelectedTeam) : PlayerInsights option =

        let teamIds =
            match selectedTeam with
            | Team t -> [ t.Id ]
            | Seven teams
            | Elleven teams -> teams |> List.map (fun t -> t.Id)

        let games =
            MatchData.findIn data.GamesByPlayer playerId
            |> List.filter (fun game -> List.contains game.TeamId teamIds)
            |> List.choose (fun game ->
                score game
                |> Option.map (fun score -> game.Id, score))

        if games.IsEmpty then
            None
        else
            let count predicate =
                games
                |> List.filter (fun (_, (goalsFor, goalsAgainst)) -> predicate goalsFor goalsAgainst)
                |> List.length

            let perGame total = float total / float games.Length
            let wins = count (>)

            let goals =
                games
                |> List.collect (fst >> MatchData.findIn data.GoalsByGame)

            let scored =
                goals
                |> List.filter (fun goal -> goal.PlayerId = Nullable playerId)

            let assisted =
                goals
                |> List.filter (fun goal -> goal.AssistedById = Nullable playerId)

            let members =
                data.Members
                |> List.map (fun m -> m.Id, m)
                |> Map.ofList

            let teammates: Teammate list =
                games
                |> List.collect (fun (gameId, (goalsFor, goalsAgainst)) ->
                    MatchData.findIn data.PlayersByGame gameId
                    |> List.filter ((<>) playerId)
                    |> List.map (fun teammateId -> teammateId, goalsFor > goalsAgainst))
                |> List.groupBy fst
                |> List.choose (fun (teammateId, results) ->
                    members
                    |> Map.tryFind teammateId
                    |> Option.map (fun m ->
                        { Name = m.Name
                          UrlName = m.UrlName
                          Games = results.Length
                          WinRate = percentage (results |> List.filter snd |> List.length) results.Length }))
                |> List.sortByDescending (fun t -> t.Games)

            let goalPartners =
                let countBy (player: Goal -> Nullable<Guid>) goals =
                    goals
                    |> List.choose (player >> Option.fromNullable)
                    |> List.countBy id
                    |> Map.ofList

                let assistsTo = assisted |> countBy (fun goal -> goal.PlayerId)
                let assistsFrom = scored |> countBy (fun goal -> goal.AssistedById)
                let countFor id = Map.tryFind id >> Option.defaultValue 0

                data.Members
                |> List.filter (fun m -> m.Id <> playerId)
                |> List.map (fun m ->
                    { Name = m.Name
                      UrlName = m.UrlName
                      AssistsTo = assistsTo |> countFor m.Id
                      AssistsFrom = assistsFrom |> countFor m.Id })
                |> List.filter (fun p -> p.Goals > 0)
                |> List.sortByDescending (fun p -> p.Goals)

            // A few games together say little about a player with hundreds of them, so the limit follows the number of games
            let minGamesTogether = max 5 (games.Length / 10)

            // The sort is stable, so teammates with the same win rate stay ordered by games together
            let byWinRate =
                teammates
                |> List.filter (fun t -> t.Games >= minGamesTogether)
                |> List.sortByDescending (fun t -> t.WinRate)

            let highestWinRate = byWinRate |> List.truncate 5

            let lowestWinRate =
                byWinRate
                |> List.skip highestWinRate.Length
                |> List.sortBy (fun t -> t.WinRate)
                |> List.truncate 5

            Some
                { Games = games.Length
                  Wins = wins
                  Draws = count (=)
                  Losses = count (<)
                  WinRate = percentage wins games.Length
                  CleanSheets = count (fun _ goalsAgainst -> goalsAgainst = 0)
                  Goals = scored.Length
                  Assists = assisted.Length
                  GoalsPerGame = perGame scored.Length
                  AssistsPerGame = perGame assisted.Length
                  AvgGoalsFor = games |> List.sumBy (snd >> fst) |> perGame
                  AvgGoalsAgainst = games |> List.sumBy (snd >> snd) |> perGame
                  MostPlayedWith = teammates |> List.truncate 10
                  MostGoalsWith = goalPartners |> List.truncate 10
                  HighestWinRate = highestWinRate
                  LowestWinRate = lowestWinRate
                  MinGamesTogether = minGamesTogether }
