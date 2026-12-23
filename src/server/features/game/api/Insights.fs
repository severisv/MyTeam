module MyTeam.Games.Insights

open MyTeam
open Shared
open System

type InsightsGame =
    { Motstander : string
      Stilling : int
      Snittalder : float }

type Insights =
    { Snittalder : float
      Kamper : InsightsGame list }

type Player =
    { FirstName : string
      BirthDate : Nullable<DateTime> }

let private calculateAverageAge dateTime attendees =
    let ages =
        attendees
        |> Seq.map((fun a -> a.BirthDate) >> fromNullable)
        |> Seq.choose id
        |> Seq.map(fun birthDate -> (dateTime - birthDate).TotalDays / 365.25)
        |> Seq.toList
    // NaN is not valid JSON, so games without any known birth date get 0
    if ages.IsEmpty then
        0.0
    else
        Math.Round(List.average ages, 2)

let get (club : Domain.Club) (teamName, year) (db : Database) =
    club.Teams
    |> List.tryFind(fun t -> t.ShortName.ToLower() = (toLower teamName))
    |> function 
    | None -> NotFound
    | Some team -> 
        let now = DateTime.Now
        query { 
            for game in db.Games do
                where
                    (game.TeamId.Value = team.Id && game.DateTime.Year = year && game.DateTime < now 
                     && game.GameType <> Nullable(0))
                leftOuterJoin ge in db.EventAttendances on (game.Id = ge.EventId) into result
                for ge in result do
                    where(ge.IsSelected)
                    select
                        ((ge.Member.FirstName, ge.Member.BirthDate), 
                         (game.Id, game.HomeScore, game.AwayScore, game.Opponent, game.DateTime, 
                          game.IsHomeTeam))
        }
        |> Seq.toList
        |> List.sortBy(fun (_, (_, _, _, _, dateTime, _)) -> dateTime)
        |> List.groupBy(fun (_, (id, _, _, _, _, _)) -> id)
        |> List.map(fun (_, value) -> 
               let (_, (_, homeScore, awayScore, opponent, dateTime, isHomeTeam)) =
                   value |> Seq.head
               
               let attendees =
                   value
                   |> List.map(fun ((firstName, birthDate), _) -> 
                          { FirstName = firstName
                            BirthDate = birthDate })
               
               let mf =
                   isHomeTeam =? (homeScore, awayScore)
                   |> fromNullable
                   |> Option.defaultValue 0
               
               let mm =
                   isHomeTeam =? (awayScore, homeScore)
                   |> fromNullable
                   |> Option.defaultValue 0
               
               { Motstander = opponent
                 Stilling = mf - mm
                 Snittalder = calculateAverageAge dateTime attendees })
        |> Seq.toList
        |> fun games -> 
            let knownAges =
                games
                |> List.map (fun g -> g.Snittalder)
                |> List.filter (fun age -> age > 0.0)

            { Snittalder =
                  if knownAges.IsEmpty then
                      0.0
                  else
                      Math.Round(List.average knownAges, 1)
              Kamper = games }
        |> OkResult
