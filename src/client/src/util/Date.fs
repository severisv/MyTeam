module Shared.Date

open System
open Shared

let private weekdays =
    [ "søn"
      "man"
      "tir"
      "ons"
      "tor"
      "fre"
      "lør" ]

let private months =
    [ "januar"
      "februar"
      "mars"
      "april"
      "mai"
      "juni"
      "juli"
      "august"
      "september"
      "oktober"
      "november"
      "desember" ]

let weekdayShort (datetime: DateTime) =
#if FABLE_COMPILER
    let datetime = datetime.ToLocalTime()
#endif
    weekdays.[int datetime.DayOfWeek]

let dayOfMonth (datetime: DateTime) =
#if FABLE_COMPILER
    let datetime = datetime.ToLocalTime()
#endif
    string datetime.Day

let monthShort (datetime: DateTime) =
#if FABLE_COMPILER
    let datetime = datetime.ToLocalTime()
#endif
    months.[datetime.Month - 1].Substring(0, 3)

let format (datetime: DateTime) =
#if FABLE_COMPILER
    let datetime = datetime.ToLocalTime()
#endif
    sprintf "%s. %i %s" weekdays.[int datetime.DayOfWeek] datetime.Day months.[datetime.Month - 1]

let formatLong (datetime: DateTime) =
#if FABLE_COMPILER
    let datetime = datetime.ToLocalTime()
#endif
    sprintf "%02i.%02i.%04i" datetime.Day datetime.Month datetime.Year

let formatShort (datetime: DateTime) =
#if FABLE_COMPILER
    let datetime = datetime.ToLocalTime()
#endif
    sprintf "%02i.%02i" datetime.Day datetime.Month


let formatTime (datetime: DateTime) =
#if FABLE_COMPILER
    let datetime = datetime.ToLocalTime()
#endif
    sprintf "%02i:%02i" datetime.Hour datetime.Minute


let tryParse (dateString: string) =
    let couldParse, parsedDate = System.DateTime.TryParse dateString

    if couldParse then
        Some parsedDate
    else
        None

let tryParseTime timeString =
    Strings.split ':' timeString
    |> List.map Number.tryParse
    |> function
        | [ Some hours; Some minutes ] when
            hours >= 0
            && hours <= 23
            && minutes >= 0
            && minutes <= 59
            ->
            TimeSpan(hours, minutes, 0) |> Some
        | _ -> None
