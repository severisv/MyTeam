namespace MyTeam

open Microsoft.Extensions.Options
open Giraffe
open Shared
open Shared.Image
open System
open Giraffe.ViewEngine


module Images =
    let getSecretOptions (ctx: HttpContext) =
        (ctx.GetService<IOptions<CloudinarySettings>>())
            .Value

    let getOptions (ctx: HttpContext) =
        getSecretOptions ctx
        |> fun opts ->
            { CloudName = opts.CloudName
              DefaultMember = opts.DefaultMember =?? ""
              DefaultArticle = opts.DefaultArticle =?? "" }

    let get ctx url getProps =
        let options = getOptions ctx
        Image.get options url getProps

    let getArticle ctx (getProps: GetProps) url =
        let options = getOptions ctx
        Image.getArticle options getProps url

    let getMember ctx (getProps: GetProps) url facebookId =
        let options = getOptions ctx
        Image.getMember options getProps url facebookId


    let uploadScripts (options: CloudinarySettings) =

        let unixTimestamp =
            int
                (DateTime.UtcNow.Subtract(new DateTime(1970, 1, 1)))
                    .TotalSeconds

        let queryString =
            sprintf "timestamp=%i%s" unixTimestamp options.ApiSecret

        let signature = Sha1.hashStringForUTF8String queryString

        // Read by client/scripts/upload.js. The secret stays on the server
        [ script [] [
              rawText
              <| sprintf
                  "window.cloudinaryUpload = { cloudName: '%s', apiKey: '%s', timestamp: '%i', signature: '%s' };"
                  options.CloudName
                  options.ApiKey
                  unixTimestamp
                  signature
          ] ]
