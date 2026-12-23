module Client.Features.Admin.ManagePlayers

open Shared.Util
open Feliz
open Shared
open System
open Thoth.Json
open Shared.Domain
open Shared.Domain.Members
open Shared.Components
open Client.Util
open Client.Components
open Shared.Components.Tables
open Shared.Components.Labels
open Shared.Image
open Fetch
open Client.Components.DropdownOptions

let containerId = "manage-players"

let fragment = Fable.React.Helpers.fragment

type Props =
    { Members: MemberWithTeamsAndRoles list
      Teams: Team list
      ImageOptions: CloudinaryOptions }



[<ReactComponent>]
let ManagePlayers (props: Props) =

    let (members, updateMembers) = React.useStateWithUpdater (props.Members)
    let (showSluttet, setShowSluttet) = React.useState false
    let (notSaved, setNotSaved) = React.useState<(string * string) option> None

    // Team and role buttons are toggles, so each click is sent
    let toggles = React.useRef (Save.Queue())

    // A status is a whole value. Its queue and the last status the server confirmed, per player
    let statuses =
        React.useRef (System.Collections.Generic.Dictionary<Guid, Save.Queue * PlayerStatus ref>())

    let updateMember playerId fn =
        updateMembers (List.mapWhen (fun m -> m.Details.Id = playerId) fn)

    let showFailure playerId (failure: Save.Failure) =
        let name =
            props.Members
            |> List.tryFind (fun m -> m.Details.Id = playerId)
            |> Option.map (fun m -> m.Details.FullName)
            |> Option.defaultValue ""

        setNotSaved (Some(name, failure.Message))

    // Shows the change at once, and undoes it if it is not saved. A toggle undoes itself.
    let toggle playerId change request =
        updateMember playerId change

        toggles.current.Add(
            request,
            function
            | Result.Ok _ -> ()
            | Result.Error failure ->
                updateMember playerId change
                showFailure playerId failure
        )

    let toggleTeam playerId teamId _ =
        toggle
            playerId
            (fun m -> { m with Teams = m.Teams |> List.toggle teamId })
            (fun () -> Http.sendRecord HttpMethod.PUT $"api/members/{playerId}/toggleteam" {| TeamId = teamId |} [])

    let toggleRole playerId role _ =
        toggle
            playerId
            (fun m -> { m with Roles = m.Roles |> List.toggle role })
            (fun () -> Http.sendRecord HttpMethod.PUT $"api/members/{playerId}/togglerole" {| Role = role |} [])

    let setStatus playerId status _ =
        let show status =
            updateMember playerId (fun m -> { m with Details = { m.Details with Status = status } })

        let (queue, confirmed) =
            match statuses.current.TryGetValue playerId with
            | (true, entry) -> entry
            | _ ->
                let current =
                    members |> List.find (fun m -> m.Details.Id = playerId)

                let entry = (Save.Queue(), ref current.Details.Status)
                statuses.current.[playerId] <- entry
                entry

        show status

        queue.Replace(
            (fun () -> Http.sendRecord HttpMethod.PUT $"api/members/{playerId}/status" {| Status = status |} []),
            fun result isLatest ->
                match result with
                | Result.Ok _ -> confirmed.Value <- status
                | Result.Error failure ->
                    if isLatest then
                        show confirmed.Value
                        showFailure playerId failure
        )


    members
    |> List.groupBy (fun m -> m.Details.Status)
    |> List.sortBy (fun (key, _) -> key)
    |> List.map (fun (status, members) ->
        Html.div [
            prop.children [
                Html.h2 [
                    prop.style [
                        style.textAlign.left
                        style.display.flex
                        style.alignItems.center
                        style.gap (0, length.px 5)
                    ]
                    prop.children [
                        Html.text (string status)
                        Html.span [
                            prop.style [
                                style.fontSize (length.px 22)
                            ]
                            prop.children [
                                Html.text $"({members.Length})"
                            ]
                        ]
                        (if status = Sluttet && not showSluttet then
                             Html.button [
                                 prop.className "link"
                                 prop.style [
                                     style.fontSize (length.px 18)
                                     style.marginLeft (length.px 5)
                                     style.marginTop (length.px 4)
                                 ]
                                 prop.onClick <| fun _ -> setShowSluttet true
                                 prop.children [ Html.text "Vis" ]
                             ]
                         else
                             Html.text "")

                        ]
                ]
                table
                    [ Striped
                      (Attribute(
                          Fable.React.Props.ClassName(
                              if status = Sluttet then
                                  "u-fade-in-on-enter"
                              else
                                  ""
                          )
                      ))
                      (Attribute(
                          Fable.React.Props.Style [
                              Fable.React.Props.CSSProp.MarginBottom "40px"
                              if status <> Sluttet || showSluttet then
                                  Fable.React.Props.CSSProp.Display Fable.React.Props.DisplayOptions.Table
                              else
                                  Fable.React.Props.CSSProp.Display Fable.React.Props.DisplayOptions.None
                          ]
                      )) ]
                    [ col [ CellType Image
                            NoSort
                            Visible(ScreenLg) ] []
                      col [ NoSort ] [ Html.text "Navn" ]
                      col [ NoSort ] [ Html.text "Lag" ]
                      col [ NoSort ] [ Html.text "Roller" ]
                      col [ NoSort ] [ Html.text "Status" ]
                      col [ NoSort ] [] ]
                    (members
                     |> List.map (fun m ->
                         tableRow [] [
                             Html.a [
                                 prop.href $"/spillere/vis/{m.Details.UrlName}"
                                 prop.children [
                                     Html.img [
                                         prop.src
                                         <| Image.getMember
                                             props.ImageOptions
                                             (fun o ->
                                                 { o with
                                                     Height = Some 40
                                                     Width = Some 40 })
                                             m.Details.Image
                                             m.Details.FacebookId
                                     ]
                                 ]
                             ]
                             Html.a [
                                 prop.href $"/spillere/vis/{m.Details.UrlName}"
                                 prop.className "black"
                                 prop.children [
                                     Html.text m.Details.FullName
                                 ]
                             ]
                             Html.div [
                                 prop.style [
                                     style.display.flex
                                     style.gap (length.px 2, length.px 2)
                                 ]
                                 prop.children (
                                     props.Teams
                                     |> List.map (fun t ->
                                         let team =
                                             m.Teams |> List.tryFind (fun team -> team = t.Id)

                                         btn [ (team
                                                |> Option.map (fun _ -> Primary)
                                                |> Option.defaultValue Default)
                                               Sm
                                               Fable.React.Props.OnClick(toggleTeam m.Details.Id t.Id) ] [
                                             Html.text (t.ShortName)
                                         ]

                                     )
                                 )
                             ]


                             Html.div [
                                 prop.style [
                                     style.display.flex
                                     style.flexWrap.wrap
                                     style.gap (length.px 2, length.px 2)
                                 ]
                                 prop.children (
                                     (m.Roles
                                      |> List.map (fun role ->
                                          label
                                              LightBlue
                                              [ Html.text (string role)
                                                Html.text " "
                                                Html.button [
                                                    prop.onClick <| toggleRole m.Details.Id role
                                                    prop.children [ Icons.remove ]
                                                ] ]))
                                     @ [ dropDownOptions
                                             (allRoles
                                              |> List.except m.Roles
                                              |> List.map (fun role ->
                                                  { Label = role |> string |> Html.text
                                                    OnClick = toggleRole m.Details.Id role }))
                                             (fun toggleOptions ->
                                                 if allRoles |> List.except m.Roles |> List.isEmpty then
                                                     Html.text ""
                                                 else
                                                     Html.button [
                                                         prop.style [
                                                             style.marginLeft (length.px 2)
                                                             style.fontSize (length.px 10)
                                                             style.minHeight (length.px 26)
                                                             style.minWidth (length.px 26)
                                                         ]
                                                         prop.onClick toggleOptions
                                                         prop.children [
                                                             Icons.add "Tildel ny rolle"
                                                         ]
                                                     ]) ]
                                 )
                             ]
                             dropDownOptions
                                 (PlayerStatus.all
                                  |> List.except [ m.Details.Status ]
                                  |> List.map (fun status ->
                                      { Label = status |> string |> Html.text
                                        OnClick = setStatus m.Details.Id status }))
                                 (fun toggleOptions ->
                                     btn [ Default
                                           Sm
                                           Fable.React.Props.OnClick toggleOptions ] [
                                         Icons.chevronDown
                                     ])


                         ]))


                ]
        ])
    |> fun sections ->
        Html.div (
            sections
            @ [ match notSaved with
                | Some (name, message) -> SaveStatus.banner (Some name) message "Lukk" (fun () -> setNotSaved None)
                | None -> Html.none ]
        )


ReactHelpers.render2 Decode.Auto.fromString<Props> containerId ManagePlayers
