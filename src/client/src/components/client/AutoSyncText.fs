module Client.Components.AutoSync.Text

open Fable.React
open Fable.React.Props
open Fable.Import
open Shared.Components
open Shared.Components.Input
open Shared.Components.Base
open Client.Util
open Client.Components
open Fetch.Types
open Feliz
open Shared.Util
open Thoth.Json

type State =
    { IsPosting: bool
      IsTouched: bool
      Error: string option }


type TextType =
    | String
    | Number

type Props =
    { Value: string
      Url: string
      Type: TextType
      OnChange: (string -> unit) option }

let componentId = "text-auto-sync"

[<ReactComponent>]
let Element (props: Props) =

    let initialState =
        { Error = None
          IsTouched = false
          IsPosting = false }
#if FABLE_COMPILER
    // A ref survives re-renders, so a pending save can still be cancelled after one
    let timeout = React.useRef 0.0
    let queue = React.useRef (Save.Queue())
    let lastValue = React.useRef props.Value

    let debounce fn wait =
        Browser.Dom.window.clearTimeout timeout.current
        timeout.current <- Browser.Dom.window.setTimeout (fn, wait, [])


    let (state, setState) = React.useStateWithUpdater initialState

    let save (value: string) =
        setState (fun state -> { state with IsTouched = true; IsPosting = true })

        let payload: StringPayload = { Value = value }

        queue.current.Replace(
            (fun () -> Http.sendRecord HttpMethod.PUT props.Url payload []),
            fun result isLatest ->
                match result with
                | Result.Ok _ -> props.OnChange |> Option.iter (fun fn -> fn value)
                | Result.Error _ -> ()

                if isLatest then
                    setState (fun state ->
                        { state with
                            IsPosting = false
                            Error =
                                match result with
                                | Result.Ok _ -> None
                                | Result.Error failure -> Some failure.Message })
        )

    let handleChange value =
        lastValue.current <- value
        queue.current.Touch()
        // The check mark was for the previous value
        setState (fun state -> { state with IsTouched = false; IsPosting = false })
        debounce (fun () -> save value) 750

    let retry () = save lastValue.current
#else
    let handleChange _ = ()
    let retry () = ()
    let state = initialState

#endif



    div [ Class $"input-text {componentId}" ] [
        div [ Class "input-field" ] [
            input [
                Class "form-control"
                Type "text"
                DefaultValue props.Value
                OnChange (fun input ->
                    let value = input.Value

                    match props.Type with
                    | Number when
                        not
                            (
                                Shared.Number.isNumber input.Value
                                || System.String.IsNullOrEmpty value
                            )
                        ->
                        ()
                    | _ -> handleChange value)
            ]
            (match state with
             | { IsPosting = true } -> Icons.spinner
             | { Error = Some _ } -> Icons.warning
             | { IsTouched = true } -> Icons.check
             | _ -> empty)
        ]
        SaveStatus.fieldError "" (Some retry) state.Error
    ]


ReactHelpers.hydrateComponent componentId Decode.Auto.fromString<Props> Element
