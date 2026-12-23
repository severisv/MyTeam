module Client.Components.AutoSync.Checkbox

open Client.Util
open Client.Components
open Fable.React
open Fable.React.Props
open Fable.Import
open Fetch.Types
open Shared.Components
open Shared.Components.Input
open Shared.Components.Base
open Feliz
open Shared.Util

/// `Saved` is what the box shows: the last value the server has confirmed
type State = { Saved: bool; Error: string option }

type Props =
    { Value: bool
      Url: string
      OnChange: (bool -> unit) option }

let internal componentId = "checkbox-auto-sync"

[<ReactComponent>]
let Element (props: Props) =

    let initialState = { Saved = props.Value; Error = None }

#if FABLE_COMPILER
    let (state, setState) = React.useState initialState
    let queue = React.useRef (Save.Queue())
    let saved = React.useRef props.Value

    let onChange value =
        props.OnChange
        |> Option.iter (fun onChange -> onChange value)

    let handleChange (isSelected: bool) =

        onChange isSelected
        setState { Saved = saved.current; Error = None }

        queue.current.Replace(
            (fun () -> Http.sendRecord HttpMethod.POST props.Url { value = isSelected } []),
            fun result isLatest ->
                match result with
                | Result.Ok _ -> saved.current <- isSelected
                | Result.Error _ -> ()

                if isLatest then
                    setState
                        { Saved = saved.current
                          Error =
                            match result with
                            | Result.Ok _ -> None
                            | Result.Error failure -> Some failure.Message }

                    onChange saved.current
        )
#else
    let state = initialState
    let handleChange _ = ()
#endif

    span [ Class $"input-checkbox {componentId}" ] [
        input [
            Class "form-control"
            Type "checkbox"
            Checked state.Saved
            OnChange(fun input -> handleChange input.Checked)
        ]
        SaveStatus.fieldError "save-error--floating" None state.Error
    ]

ReactHelpers.hydrateComponent componentId Thoth.Json.Decode.Auto.fromString<Props> Element
