module MyTeam.Players.Pages.Insights

open Giraffe.ViewEngine
open MyTeam
open Shared
open Shared.Domain
open MyTeam.Views
open MyTeam.Views.BaseComponents
open Shared.Domain.Members
open MyTeam.Players
open MyTeam.Players.Pages
open MyTeam.Stats
open Shared.Components
open Shared.Components.Nav
open System

let private decimals count (value: float) = value.ToString(sprintf "F%d" count)
let private percent (value: float) = sprintf "%.0f\u00A0%%" value

let private insightsSection title children =
    section [] (h3 [] [ encodedText title ] :: children)

/// Two columns of names and values, without a header
let private facts rows =
    table [ _class "table" ] [
        tbody [] [
            for (name: string, value) in rows do
                tr [] [
                    td [] [ encodedText name ]
                    td [ _class "table-align--right" ] value
                ]
        ]
    ]

/// A row per player, where all columns after the name are numbers
let private playerTable (columns: string list) rows =
    table [ _class "table" ] [
        thead [] [
            tr [] [
                th [] [ encodedText "Spiller" ]
                for column in columns do
                    th [ _class "table-align--right" ] [
                        encodedText column
                    ]
            ]
        ]
        tbody [] [
            for (name: string, urlName, values: string list) in rows do
                tr [] [
                    td [] [
                        a [ _href <| Common.showPlayerInsightsUrl urlName ] [
                            encodedText name
                        ]
                    ]
                    for value in values do
                        td [ _class "table-align--right" ] [
                            encodedText value
                        ]
                ]
        ]
    ]

let private teammateTable (teammates: Teammate list) =
    teammates
    |> List.map (fun t -> t.Name, t.UrlName, [ string t.Games; percent t.WinRate ])
    |> playerTable [ "Kamper"; "Seiersprosent" ]

let private insightsView (insights: PlayerInsights) =

    let totalAndPerGame (total: int) perGame =
        [ span [ _class "text-muted" ] [
              encodedText
              <| sprintf "%s per kamp" (decimals 2 perGame)
          ]
          strong [] [
              encodedText <| string total
          ] ]

    let text value = [ encodedText value ]

    let winRateNote =
        p [ _class "text-muted" ] [
            encodedText
            <| sprintf "Minst %d kamper sammen" insights.MinGamesTogether
        ]

    div [ _class "insights" ] [
        insightsSection
            "Kamper"
            [ facts [
                  "Kamper spilt", text <| string insights.Games
                  "Seier–uavgjort–tap",
                  text
                  <| sprintf "%d–%d–%d" insights.Wins insights.Draws insights.Losses
                  "Seiersprosent", text <| percent insights.WinRate
                  "Snittresultat",
                  text
                  <| sprintf "%s–%s" (decimals 1 insights.AvgGoalsFor) (decimals 1 insights.AvgGoalsAgainst)
                  "Holdt nullen", text <| string insights.CleanSheets
              ] ]
        insightsSection
            "Mål og assists"
            [ facts [
                  "Mål", totalAndPerGame insights.Goals insights.GoalsPerGame
                  "Assists", totalAndPerGame insights.Assists insights.AssistsPerGame
              ] ]
        insightsSection "Spilt mest med" [ teammateTable insights.MostPlayedWith ]
        insightsSection
            "Flest mål sammen"
            [ if insights.MostGoalsWith.IsEmpty then
                  p [ _class "text-muted" ] [
                      encodedText "Ingen mål sammen med lagkamerater ennå"
                  ]
              else
                  insights.MostGoalsWith
                  |> List.map (fun p ->
                      p.Name,
                      p.UrlName,
                      [ string p.AssistsTo
                        string p.AssistsFrom
                        string p.Goals ])
                  |> playerTable [
                      "Assist til"
                      "Assist fra"
                      "Mål"
                     ] ]
        if not insights.HighestWinRate.IsEmpty then
            insightsSection
                "Vinner oftest med"
                [ winRateNote
                  teammateTable insights.HighestWinRate ]
        if not insights.LowestWinRate.IsEmpty then
            insightsSection
                "Vinner sjeldnest med"
                [ winRateNote
                  teammateTable insights.LowestWinRate ]
    ]

let view (club: Club) (user: User option) urlName selectedTeamShortName (ctx: HttpContext) =

    let data = MatchData.get ctx club

    match data.Members
          |> List.tryFind (fun m -> String.Equals(m.UrlName, urlName, StringComparison.OrdinalIgnoreCase))
        with
    | None -> NotFound
    | Some player ->

        // Get active players for sidebar
        let players =
            data.Members
            |> List.filter (fun m -> m.Status = player.Status)

        // Get teams where player has games (excluding treningskamp)
        let playerGames = MatchData.findIn data.GamesByPlayer player.Id

        let playerTeams =
            club.Teams
            |> List.filter (fun t ->
                playerGames
                |> List.exists (fun game -> game.TeamId = t.Id))

        // Count appearances per team to find the team with most games
        let teamAppearances =
            playerGames
            |> List.countBy (fun game -> game.TeamId)
            |> List.sortByDescending snd

        // Determine which league types player has played in
        let playerLeagueTypes =
            playerTeams
            |> List.map (fun t -> t.LeagueType)
            |> List.distinct

        // Select team based on URL parameter
        let selectedTeam =
            match selectedTeamShortName with
            | None ->
                // Select team with most appearances, fallback to first team
                match teamAppearances with
                | (topTeamId, _) :: _ ->
                    playerTeams
                    |> List.tryFind (fun t -> t.Id = topTeamId)
                    |> Option.map MyTeam.Stats.Team
                | [] ->
                    playerTeams
                    |> List.tryHead
                    |> Option.map MyTeam.Stats.Team
            | Some s when (s |> toLower) = "ellever" ->
                let teams =
                    playerTeams
                    |> List.filter (fun t -> t.LeagueType = Ellever)

                if teams.IsEmpty then
                    None
                else
                    Some(MyTeam.Stats.Elleven teams)
            | Some s when (s |> toLower) = "syver" ->
                let teams =
                    playerTeams
                    |> List.filter (fun t -> t.LeagueType = Syver)

                if teams.IsEmpty then
                    None
                else
                    Some(MyTeam.Stats.Seven teams)
            | Some s ->
                playerTeams
                |> List.tryFind (fun t -> t.ShortName |> toLower = (s |> toLower))
                |> Option.map MyTeam.Stats.Team

        match selectedTeam with
        | None -> NotFound
        | Some selectedTeam ->

            let insights = InsightsQueries.get data player.Id selectedTeam

            let insightsUrl team =
                let teamPart =
                    match team with
                    | MyTeam.Stats.Seven _ -> "syver"
                    | MyTeam.Stats.Elleven _ -> "ellever"
                    | MyTeam.Stats.Team t -> t.ShortName

                sprintf "/spillere/vis/%s/innsikt/%s" player.UrlName teamPart

            let isSelected url = insightsUrl selectedTeam = url

            [ mtMain [] [
                  block [ _class "player-insights" ] [
                      !!(Tabs.tabs
                          [ Fable.React.Props.Class "team-nav stats-nav" ]
                          ((playerTeams
                            |> List.map (fun team ->
                                { Text = team.ShortName
                                  ShortText = team.ShortName
                                  Icon = Some <| Icons.team ""
                                  Url = insightsUrl (MyTeam.Stats.Team team) }))
                           @ (playerLeagueTypes
                              |> List.filter (fun leagueType ->
                                  // Only show aggregated tabs if there are multiple teams of this type
                                  let teamsOfType =
                                      playerTeams
                                      |> List.filter (fun t -> t.LeagueType = leagueType)

                                  teamsOfType.Length > 1)
                              |> List.map (fun leagueType ->
                                  let text =
                                      if playerLeagueTypes.Length > 1 then
                                          (match leagueType with
                                           | Syver -> "7'er"
                                           | Ellever -> "11'er")
                                      else
                                          "Samlet"

                                  { Text = sprintf "Samlet %s" text
                                    ShortText = text
                                    Icon = None
                                    Url =
                                      insightsUrl (
                                          match leagueType with
                                          | Syver -> MyTeam.Stats.Seven []
                                          | Ellever -> MyTeam.Stats.Elleven []
                                      ) })))
                          isSelected)

                      hr []

                      match insights with
                      | None ->
                          div [ _class "alert alert-info" ] [
                              encodedText "Ingen kamper med resultat for dette laget ennå."
                          ]
                      | Some insights -> insightsView insights
                  ]
              ]

              // Add sidebar with active players (links to insights pages)
              Common.sidebar player.Status players player.UrlName Common.showPlayerInsightsUrl

              emptyText ]
            |> layout club user (fun o -> { o with Title = player.FullName }) ctx
            |> OkResult
