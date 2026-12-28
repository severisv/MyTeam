module Shared.Components.Base

open Fable.React
open Fable.React.Props
open Shared.Util

let whitespace = str " "
let empty = str ""
let fr = fragment

/// The popover is shown by server/client/scripts/popover.js
let tooltip (message: string) attr children =
    a
        (Html.mergeClasses
            [ Class "mt-popover"
              Href "javascript:void(0);"
              HTMLAttr.Custom("data-content", message)
              HTMLAttr.Custom("data-placement", "right") ]
            attr)
        children

let (=>) optn fn =
    optn |> Option.map fn |> Option.defaultValue empty

let (&?) shouldShow element = if shouldShow then element else empty


let (!>) fn = fun _ -> fn ()
