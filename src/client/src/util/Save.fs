// Every request that saves something goes through here, so that only a confirmed save counts as one
module Client.Util.Save

open Fable.Core
open Fetch

type Failure =
    { Status: int
      Message: string
      Errors: Shared.ValidationError list }

let private failure status message =
    Result.Error
        { Status = status
          Message = message
          Errors = [] }

/// Ok only when the server answered that the request succeeded
let run (request: unit -> JS.Promise<Response>) : JS.Promise<Result<Response, Failure>> =
    promise {
        // Sending throws if the payload can't be made, which is not a connection problem
        let pending = request ()
        let! response = pending |> Promise.result

        match response with
        | Result.Error e ->
            Browser.Dom.console.error (sprintf "%O" e)
            return failure 0 SaveError.noConnection
        | Result.Ok res when SaveError.isLoginRedirect res.Redirected res.Url -> return failure res.Status SaveError.loggedOut
        | Result.Ok res when not res.Ok ->
            Browser.Dom.console.error (sprintf "Received %i from server: %s" res.Status res.StatusText)
            let! body = res.text ()

            return
                Result.Error
                    { Status = res.Status
                      Message = SaveError.describe res.Status body
                      Errors =
                        if res.Status = 400 then
                            SaveError.validationErrors body
                        else
                            [] }
        | Result.Ok res -> return Result.Ok res
    }
    |> Promise.catch (fun e ->
        Browser.Dom.console.error (sprintf "%O" e)
        failure 0 SaveError.unknown)

/// The saves of one thing, sent one at a time so that the server gets them in the order they were made.
type Queue() =
    // Not set up front: components are also constructed on the server, where there are no promises
    let mutable tail: JS.Promise<unit> option = None
    let mutable latest = 0

    let enqueue (job: unit -> JS.Promise<unit>) =
        let previous = tail |> Option.defaultWith (fun () -> Promise.lift ())

        tail <-
            previous
            |> Promise.bind job
            |> Promise.catch (fun e -> Browser.Dom.console.error (sprintf "%O" e))
            |> Some

    /// The value has changed, so the result of an earlier save no longer describes it
    member _.Touch() = latest <- latest + 1

    /// For a save of a whole value: one that has not been sent yet is dropped when a newer one arrives.
    /// The second argument to `onResult` is false when the value has changed since this save was made.
    member _.Replace(request: unit -> JS.Promise<Response>, onResult: Result<Response, Failure> -> bool -> unit) =
        latest <- latest + 1
        let id = latest

        enqueue (fun () ->
            if id <> latest then
                Promise.lift ()
            else
                run request |> Promise.map (fun result -> onResult result (id = latest)))

    /// For changes that all have to be sent, such as toggles
    member _.Add(request: unit -> JS.Promise<Response>, onResult: Result<Response, Failure> -> unit) =
        enqueue (fun () -> run request |> Promise.map onResult)
