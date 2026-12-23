module Client.Components.AutoSync.TextArea

open Browser
open Fable.Core
open Fable.React
open Fable.React.Props
open Fable.Import
open Fetch.Types
open Client.Util
open Client.Components
open Shared.Components
open Shared.Components.Input
open Shared.Components.Base

type TextareaState =
    { IsPosting: bool
      IsTouched: bool
      Error: string option }

type TextareaProps =
    { Value: string
      Url: string
      Placeholder: string option }

type Textarea(props) =
    inherit Component<TextareaProps, TextareaState>(props)

    do
        ``base``.setInitState (
            { Error = None
              IsTouched = false
              IsPosting = false }
        )

    let mutable timeout = 0.0
    let mutable lastValue = props.Value
    let queue = Save.Queue()

    member this.debounce fn wait =
        Browser.Dom.window.clearTimeout timeout
        timeout <- Browser.Dom.window.setTimeout (fn, wait, [])

    member this.save(value: string) =
        this.setState (fun state _ -> { state with IsTouched = true; IsPosting = true })

        let url = this.props.Url
        let payload: StringPayload = { Value = value }

        queue.Replace(
            (fun () -> Http.sendRecord HttpMethod.PUT url payload []),
            fun result isLatest ->
                if isLatest then
                    this.setState (fun state _ ->
                        { state with
                            IsPosting = false
                            Error =
                                match result with
                                | Result.Ok _ -> None
                                | Result.Error failure -> Some failure.Message })
        )

    override this.render() =
        let handleChange (value: string) =
            lastValue <- value
            queue.Touch()
            // The check mark was for the previous value
            this.setState (fun state _ -> { state with IsTouched = false; IsPosting = false })
            this.debounce (fun () -> this.save value) 750

        let props = this.props

        div [ Class "input-textarea" ] [
            div [ Class "input-field" ] [
                textarea [ Class "form-control"
                           Placeholder(props.Placeholder |> Option.defaultValue "")
                           DefaultValue props.Value
                           OnChange(fun input -> handleChange input.Value) ] []
                (match this.state with
                 | { IsPosting = true } -> Icons.spinner
                 | { Error = Some _ } -> Icons.warning
                 | { IsTouched = true } -> Icons.check
                 | _ -> empty)
            ]
            SaveStatus.fieldError "" (Some(fun () -> this.save lastValue)) this.state.Error
        ]

let render model = ofType<Textarea, _, _> model []
