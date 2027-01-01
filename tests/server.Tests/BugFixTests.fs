/// Regression tests. The database is always an in-memory SQLite one and nothing uses the network.
module Server.Tests.BugFixTests

open System
open System.Collections.Generic
open System.IO
open System.Linq
open System.Net
open System.Net.Http
open System.Security.Claims
open System.Security.Cryptography
open System.Text
open System.Text.RegularExpressions
open System.Threading.Tasks
open Microsoft.AspNetCore.DataProtection
open Microsoft.AspNetCore.Http
open Microsoft.Data.Sqlite
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Giraffe
open MyTeam
open MyTeam.Models
open MyTeam.Models.Domain
open Shared.Domain
open Shared.Domain.Members
open Shared.Components.Input
open Xunit

let private clubId = Guid.NewGuid()
let private teamId = Guid.NewGuid()
let private memberId = Guid.NewGuid()

type private Fixture() =
    let connection = new SqliteConnection("Data Source=:memory:")

    let createContext () =
        new ApplicationDbContext(
            DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(
                connection
            )
                .Options
        )

    do
        connection.Open()
        use db = createContext ()
        db.Database.EnsureCreated() |> ignore

        db.Clubs.Add(Club(Id = clubId, ClubIdentifier = "wamkam", ShortName = "WK", Name = "Wam-Kam", Logo = "logo"))
        |> ignore

        db.Teams.Add(Team(Id = teamId, ClubId = clubId, ShortName = "A", Name = "A-lag"))
        |> ignore

        db.Members.Add(
            Member(
                Id = memberId,
                ClubId = clubId,
                FirstName = "Ola",
                LastName = "Nordmann",
                UserName = "admin@example.test",
                UrlName = "ola",
                RolesString = "Admin",
                ProfileIsConfirmed = true
            )
        )
        |> ignore

        db.SaveChanges() |> ignore

    let services = ServiceCollection()

    do
        services
            .AddLogging()
            .AddMemoryCache()
            .AddScoped<ApplicationDbContext>(fun _ -> createContext ())
            .AddSingleton<IConfiguration>(ConfigurationBuilder().Build())
            .AddSingleton<IHostEnvironment>(Microsoft.Extensions.Hosting.Internal.HostingEnvironment(EnvironmentName = "Test"))
            .AddSingleton<Json.ISerializer>(Giraffe.NewtonsoftJson.Serializer(Newtonsoft.Json.JsonSerializerSettings()))
            .AddAntiforgery()
        |> ignore

        services
            .AddDataProtection()
            .UseEphemeralDataProtectionProvider()
        |> ignore

    let provider = services.BuildServiceProvider()

    member _.Db() = createContext ()

    /// A request against this database. A username makes it authenticated.
    member x.Request(method: string, path: string, ?userName: string) =
        let ctx = DefaultHttpContext()
        ctx.RequestServices <- provider.CreateScope().ServiceProvider
        ctx.Request.Method <- method
        ctx.Request.Path <- PathString path
        ctx.Request.Host <- HostString "localhost"
        ctx.Response.Body <- new MemoryStream()

        userName
        |> Option.iter (fun name -> ctx.User <- ClaimsPrincipal(ClaimsIdentity([ Claim(ClaimTypes.Name, name) ], "test")))

        ctx

    interface IDisposable with
        member _.Dispose() = connection.Dispose()

let private body (ctx: HttpContext) =
    ctx.Response.Body.Position <- 0L
    (new StreamReader(ctx.Response.Body)).ReadToEnd()

let private run (ctx: HttpContext) =
    let next: HttpFunc = Some >> Task.FromResult

    Server.App.webApp next ctx
    |> Async.AwaitTask
    |> Async.RunSynchronously
    |> ignore

let private club =
    { Id = ClubId clubId
      ClubId = "wamkam"
      ShortName = "WK"
      Name = "Wam-Kam"
      Teams =
        [ { Id = teamId
            ShortName = "A"
            Name = "A-lag"
            LeagueType = Ellever } ]
      Favicon = ""
      Logo = "" }

// Fines

let private addRateWithFine (fixture: Fixture) =
    use db = fixture.Db()

    let rate =
        RemedyRate(ClubId = clubId, Name = "Forsent", Description = "", Rate = 50)

    db.RemedyRates.Add(rate) |> ignore

    db.Fines.Add(Fine(MemberId = memberId, RemedyRateId = rate.Id, Amount = 50, Issued = DateTime(2025, 3, 1), RateName = "Forsent"))
    |> ignore

    db.SaveChanges() |> ignore
    rate.Id

[<Fact>]
let ``Deleting a remedy rate keeps the fines given on it`` () =
    use fixture = new Fixture()
    let rateId = addRateWithFine fixture

    do
        use db = fixture.Db()

        Server.Features.Fines.Api.deleteRemedyRate club rateId db
        |> ignore

    use db = fixture.Db()
    Assert.Equal(1, db.Fines.Count())
    Assert.True(db.RemedyRates.Single().IsDeleted)
    Assert.Empty(Server.Features.Fines.Api.listRemedyRates club db)
    Assert.Equal<int list>([ 2025 ], Server.Features.Fines.Common.getYears db club.Id)

[<Fact>]
let ``A fine can't be added on a deleted rate`` () =
    use fixture = new Fixture()
    let rateId = addRateWithFine fixture

    do
        use db = fixture.Db()

        Server.Features.Fines.Api.deleteRemedyRate club rateId db
        |> ignore

    let ctx = fixture.Request("POST", "/api/fines")

    let result =
        Server.Features.Fines.Api.add
            club
            ctx
            { Id = None
              MemberId = memberId
              RateId = rateId
              RateName = "Forsent"
              Amount = 50
              Comment = ""
              Date = DateTime.Now }

    Assert.True(result.IsUnauthorized)

[<Fact>]
let ``The first payment information is saved`` () =
    use fixture = new Fixture()
    let ctx = fixture.Request("PUT", "/api/payments/information")

    Server.Features.Fines.Api.setPaymentInformation club ctx { Value = "Konto 1" }
    |> ignore

    Server.Features.Fines.Api.setPaymentInformation club (fixture.Request("PUT", "/")) { Value = "Konto 2" }
    |> ignore

    use db = fixture.Db()
    Assert.Equal("Konto 2", db.PaymentInformation.Single().Info)

// Return URLs

[<Theory>]
[<InlineData("/", true)>]
[<InlineData("/intern?a=1&b=2", true)>]
[<InlineData("//evil.test", false)>]
[<InlineData("/\\evil.test", false)>]
[<InlineData("https://evil.test", false)>]
[<InlineData("javascript:alert(1)", false)>]
[<InlineData("evil", false)>]
[<InlineData("/\t/evil.test", false)>]
[<InlineData("", false)>]
let ``Only local return URLs are used`` (url: string, expected: bool) =
    let ctx = DefaultHttpContext()
    ctx.Request.QueryString <- QueryString("?returnUrl=" + Uri.EscapeDataString url)

    Assert.Equal(expected, (MyTeam.Request.returnUrl ctx).IsSome)

[<Fact>]
let ``Access denied encodes the return URL once`` () =
    let ctx = DefaultHttpContext()
    ctx.Request.Path <- PathString "/intern"
    ctx.Request.QueryString <- QueryString "?a=1&b=2"
    let next: HttpFunc = Some >> Task.FromResult

    (Server.Authorization.accessDenied next ctx)
        .Wait()

    Assert.Equal("/konto/innlogging?returnUrl=%2Fintern%3Fa%3D1%26b%3D2", string ctx.Response.Headers.Location)

// Script escaping

/// Evaluates the body of a single-quoted JavaScript string literal
let private evaluateLiteral (literal: string) =
    Regex.Replace(
        literal,
        @"\\(u[0-9a-fA-F]{4}|.)",
        fun (m: Match) ->
            match m.Groups.[1].Value with
            | "n" -> "\n"
            | "r" -> "\r"
            | u when u.Length = 5 -> string (char (Convert.ToInt32(u.Substring 1, 16)))
            | c -> c
    )

[<Fact>]
let ``JSON embedded in a script can't end it and decodes unchanged`` () =
    let json =
        Json.fableSerialize
            {| Text = "'quoted' \"double\" back\\slash \\u003c\r\nnew </script><script>alert(1)</script> <!-- æøå \u2028 \u2029" |}

    let escaped = MyTeam.Client.escapeForScript json

    Assert.DoesNotContain("<", escaped)
    Assert.DoesNotContain("\u2028", escaped)
    Assert.DoesNotContain("\u2029", escaped)
    Assert.Equal(json, evaluateLiteral escaped)

// Facebook signed_request

let private base64Url (bytes: byte []) =
    Convert
        .ToBase64String(bytes)
        .TrimEnd('=')
        .Replace('+', '-')
        .Replace('/', '_')

let private sign (secret: string) (payload: string) =
    use hmac = new HMACSHA256(Encoding.UTF8.GetBytes secret)

    base64Url (hmac.ComputeHash(Encoding.UTF8.GetBytes payload))
    + "."
    + payload

[<Theory>]
[<InlineData("1")>]
[<InlineData("12")>]
[<InlineData("123")>]
[<InlineData("?>?>?>~~~")>]
let ``A signed request is decoded whatever the padding`` (userId: string) =
    let payload =
        base64Url (Encoding.UTF8.GetBytes(sprintf """{"user_id":"%s"}""" userId))

    let result =
        MyTeam.Account.RequestDeletion.parseSignedRequest "secret" (sign "secret" payload)

    Assert.Equal(Some userId, result)

[<Fact>]
let ``A signed request with the wrong signature is rejected`` () =
    let payload = base64Url (Encoding.UTF8.GetBytes """{"user_id":"1"}""")

    Assert.Equal(None, MyTeam.Account.RequestDeletion.parseSignedRequest "secret" (sign "other" payload))
    Assert.Equal(None, MyTeam.Account.RequestDeletion.parseSignedRequest null (sign "secret" payload))

// Members without a username

[<Fact>]
let ``Changing a member without a username doesn't crash`` () =
    use fixture = new Fixture()

    let id =
        use db = fixture.Db()
        let m = Member(ClubId = clubId, FirstName = "Kari", LastName = "Uten")
        db.Members.Add(m) |> ignore
        db.SaveChanges() |> ignore
        m.Id

    let ctx = fixture.Request("PUT", "/")
    use db = fixture.Db()

    MyTeam.Members.Persistence.setStatus db club.Id id PlayerStatus.Aktiv
    |> Server.Common.Tenant.clearUserCache ctx club.Id

    Server.Common.Tenant.clearUserCache ctx club.Id (UserId null)

// Insights

[<Fact>]
let ``Insights without games has no NaN`` () =
    use fixture = new Fixture()
    use db = fixture.Db()

    match MyTeam.Games.Insights.get club ("A", 2025) db with
    | OkResult insights -> Assert.Equal(0.0, insights.Snittalder)
    | other -> failwithf "Unexpected %A" other

[<Fact>]
let ``Insights without birth dates has no NaN`` () =
    use fixture = new Fixture()

    do
        use db = fixture.Db()

        let game =
            Event(
                ClubId = clubId,
                TeamId = Nullable teamId,
                Type = 2, // Kamp
                GameType = Nullable 1,
                Opponent = "Ham",
                Location = "Briskeby",
                DateTime = DateTime(2025, 5, 1)
            )

        db.Events.Add(game) |> ignore

        db.EventAttendances.Add(EventAttendance(EventId = game.Id, MemberId = memberId, IsSelected = true))
        |> ignore

        db.SaveChanges() |> ignore

    use db = fixture.Db()

    match MyTeam.Games.Insights.get club ("A", 2025) db with
    | OkResult insights ->
        Assert.Equal(0.0, insights.Snittalder)
        Assert.Equal(0.0, (Assert.Single insights.Kamper).Snittalder)
    | other -> failwithf "Unexpected %A" other

// Email

type private CapturingLogger(lines: List<string>) =
    interface ILogger with
        member _.BeginScope(_) = null
        member _.IsEnabled(_) = true

        member _.Log(_, _, state, ex, formatter) = lines.Add(formatter.Invoke(state, ex))

type private CapturingProvider(lines: List<string>) =
    interface ILoggerProvider with
        member _.CreateLogger(_) = CapturingLogger(lines)
        member _.Dispose() = ()

type private FakeResend(status: HttpStatusCode, sent: List<string>) =
    inherit HttpMessageHandler()

    override _.SendAsync(request, _) =
        sent.Add(string request.RequestUri)
        let response = new HttpResponseMessage(status)
        response.Content <- new StringContent("""{"message":"bad address person@example.test"}""")
        Task.FromResult response

type private FakeClientFactory(handler: HttpMessageHandler) =
    interface IHttpClientFactory with
        member _.CreateClient(_) = new HttpClient(handler, false)

let private sendEmail (readOnly: string) status =
    let lines = List<string>()
    let sent = List<string>()

    let config =
        ConfigurationBuilder()
            .AddInMemoryCollection([ KeyValuePair("ReadOnly", readOnly) ])
            .Build()

    let services =
        ServiceCollection()
            .AddLogging(fun b ->
                b.AddProvider(new CapturingProvider(lines))
                |> ignore)
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IHttpClientFactory>(FakeClientFactory(new FakeResend(status, sent)))
            .BuildServiceProvider()

    let error =
        try
            (Services.Utils.Email.send services "person@example.test" "Nullstill passord" "<a href=\"/x?code=SECRET\">her</a>")
                .GetAwaiter()
                .GetResult()

            ""
        with
        | e -> e.Message

    String.concat "\n" lines + "\n" + error, sent.Count

[<Theory>]
[<InlineData(HttpStatusCode.OK)>]
[<InlineData(HttpStatusCode.BadRequest)>]
let ``Email logs and errors hold no address or body`` (status: HttpStatusCode) =
    let output, sent = sendEmail "false" status

    Assert.Equal(1, sent)
    Assert.DoesNotContain("person@example.test", output)
    Assert.DoesNotContain("SECRET", output)

[<Fact>]
let ``No email is sent in read-only mode`` () =
    let output, sent = sendEmail "true" HttpStatusCode.OK

    Assert.Equal(0, sent)
    Assert.Contains("Read-only mode: email not sent", output)

// Routes

[<Fact>]
let ``The member list requires login`` () =
    use fixture = new Fixture()
    let ctx = fixture.Request("GET", "/api/members")
    run ctx

    Assert.Equal(401, ctx.Response.StatusCode)
    Assert.DoesNotContain("Nordmann", body ctx)

[<Fact>]
let ``The compact member list is still public`` () =
    use fixture = new Fixture()
    let ctx = fixture.Request("GET", "/api/members/compact")
    run ctx

    Assert.Contains("Nordmann", body ctx)

let private facebookId = "1234567890123456"

let private addFacebookMember (fixture: Fixture) =
    use db = fixture.Db()

    db.Members.Add(Member(ClubId = clubId, FirstName = "Kari", LastName = "Hansen", UrlName = "kari", FacebookId = facebookId))
    |> ignore

    db.SaveChanges() |> ignore

let private compactMembers (fixture: Fixture) (userName: string option) (fableJson: bool) =
    let ctx = fixture.Request("GET", "/api/members/compact", ?userName = userName)

    if fableJson then
        ctx.Request.Headers.["json-mode"] <- Microsoft.Extensions.Primitives.StringValues "fable"

    run ctx
    body ctx

let private addGameWithSquad (fixture: Fixture) =
    addFacebookMember fixture
    use db = fixture.Db()
    let kari = db.Members.Single(fun m -> m.FacebookId = facebookId)
    let game = Event(ClubId = clubId, TeamId = Nullable teamId, DateTime = DateTime(2025, 5, 1), Opponent = "Motstander", Location = "x")
    db.Events.Add(game) |> ignore
    db.EventAttendances.Add(EventAttendance(EventId = game.Id, MemberId = kari.Id, IsSelected = true)) |> ignore
    db.SaveChanges() |> ignore
    game.Id

let private squad (fixture: Fixture) (gameId: Guid) (userName: string option) (fableJson: bool) =
    let ctx = fixture.Request("GET", $"/api/games/{gameId}/squad", ?userName = userName)

    if fableJson then
        ctx.Request.Headers.["json-mode"] <- Microsoft.Extensions.Primitives.StringValues "fable"

    run ctx
    body ctx

[<Theory>]
[<InlineData(true)>]
[<InlineData(false)>]
let ``Anonymous squad responses contain no Facebook id`` (fableJson: bool) =
    use fixture = new Fixture()
    let gameId = addGameWithSquad fixture

    for userName in [ None; Some "stranger@example.test" ] do
        let json = squad fixture gameId userName fableJson
        Assert.Contains("Hansen", json)
        Assert.DoesNotContain(facebookId, json)

[<Fact>]
let ``Members still get Facebook ids in the squad`` () =
    use fixture = new Fixture()
    let gameId = addGameWithSquad fixture

    Assert.Contains(facebookId, squad fixture gameId (Some "admin@example.test") true)

[<Fact>]
let ``The anonymous squad can still be decoded by the client`` () =
    use fixture = new Fixture()
    let gameId = addGameWithSquad fixture

    match Thoth.Json.Net.Decode.Auto.fromString<Member list> (squad fixture gameId None true) with
    | Ok members -> Assert.Contains(members, (fun (m: Shared.Domain.Members.Member) -> m.LastName = "Hansen" && m.FacebookId = ""))
    | Error error -> failwith error

[<Theory>]
[<InlineData(true)>]
[<InlineData(false)>]
let ``Anonymous responses contain no Facebook id`` (fableJson: bool) =
    use fixture = new Fixture()
    addFacebookMember fixture

    // Signed in without being a member of the club counts as anonymous
    for userName in [ None; Some "stranger@example.test" ] do
        let json = compactMembers fixture userName fableJson
        Assert.Contains("Hansen", json)
        Assert.DoesNotContain(facebookId, json)

[<Fact>]
let ``Members still get Facebook ids in the compact list`` () =
    use fixture = new Fixture()
    addFacebookMember fixture

    Assert.Contains(facebookId, compactMembers fixture (Some "admin@example.test") true)

[<Fact>]
let ``The anonymous compact list can still be decoded by the client`` () =
    use fixture = new Fixture()
    addFacebookMember fixture

    match Thoth.Json.Net.Decode.Auto.fromString<Member list> (compactMembers fixture None true) with
    | Ok members -> Assert.Contains(members, (fun (m: Shared.Domain.Members.Member) -> m.LastName = "Hansen" && m.FacebookId = ""))
    | Error error -> failwith error

let private addArticle (fixture: Fixture) =
    use db = fixture.Db()

    db.Articles.Add(Article(ClubId = clubId, Name = "nytt", Headline = "Nytt", Content = "x", Published = DateTime.Now))
    |> ignore

    db.SaveChanges() |> ignore

[<Fact>]
let ``A GET does not delete an article`` () =
    use fixture = new Fixture()
    addArticle fixture
    let ctx = fixture.Request("GET", "/nyheter/slett/nytt", "admin@example.test")
    run ctx

    use db = fixture.Db()
    Assert.Equal(1, db.Articles.Count())
    let html = body ctx
    Assert.Contains("action=\"/nyheter/slett/nytt\"", html)
    Assert.Contains("__RequestVerificationToken", html)

[<Fact>]
let ``Statistics for a team without games renders`` () =
    use fixture = new Fixture()
    let ctx = fixture.Request("GET", "/statistikk")
    run ctx

    Assert.Contains("Ingen kamper er registrert", WebUtility.HtmlDecode(body ctx))

// Scheduled refresh

[<Fact>]
let ``Discarded changes are not saved later`` () =
    use fixture = new Fixture()
    use db = fixture.Db()
    db.Clubs.Single().Name <- "Changed"

    db.Events.Add(Event(ClubId = clubId, EventTeams = List<EventTeam>([ EventTeam(TeamId = teamId) ])))
    |> ignore

    Database.discardChanges db
    db.SaveChanges() |> ignore

    use check = fixture.Db()
    Assert.Equal("Wam-Kam", check.Clubs.Single().Name)
    Assert.Equal(0, check.Events.Count())
    Assert.Equal(0, check.EventTeams.Count())

// Antiforgery

let private admin = "admin@example.test"

/// Loads a page with a form, and posts that form with its token and cookie
let private postForm
    (fixture: Fixture)
    (formPage: string)
    (action: string)
    (userName: string)
    (withToken: bool)
    (fields: (string * string) list)
    =
    let page = fixture.Request("GET", formPage, userName)
    run page

    // The page header has a logout form with its own token, so look inside the form being posted
    let form =
        Regex.Matches(body page, "<form[^>]*>.*?</form>", RegexOptions.Singleline)
        |> Seq.map (fun m -> m.Value)
        |> Seq.find (fun f ->
            WebUtility
                .HtmlDecode(f.Substring(0, f.IndexOf '>'))
                .Contains(sprintf "action=\"%s\"" action))

    let input = Regex.Match(form, "<input[^>]*__RequestVerificationToken[^>]*>")
    Assert.True(input.Success, "The form has no antiforgery token")

    let token =
        WebUtility.HtmlDecode(
            Regex
                .Match(
                    input.Value,
                    "value=\"([^\"]*)\""
                )
                .Groups.[1]
                .Value
        )

    let ctx = fixture.Request("POST", action, userName)

    let cookie = (string page.Response.Headers.SetCookie).Split(';').[0]

    let fields =
        if withToken then
            ctx.Request.Headers.Cookie <- cookie
            ("__RequestVerificationToken", token) :: fields
        else
            fields

    let content =
        new FormUrlEncodedContent(
            fields
            |> List.map (fun (k, v) -> KeyValuePair(k, v))
        )

    ctx.Request.ContentType <- "application/x-www-form-urlencoded"
    ctx.Request.Body <- new MemoryStream(content.ReadAsByteArrayAsync().Result)
    ctx

let private articleCount (fixture: Fixture) =
    use db = fixture.Db()
    db.Articles.Count()

let private addPlayer (fixture: Fixture) =
    use db = fixture.Db()

    db.Members.Add(
        Member(
            ClubId = clubId,
            FirstName = "Per",
            LastName = "Spiller",
            UserName = "player@example.test",
            UrlName = "per",
            ProfileIsConfirmed = true
        )
    )
    |> ignore

    db.SaveChanges() |> ignore

[<Fact>]
let ``The delete confirmation form deletes the article`` () =
    use fixture = new Fixture()
    addArticle fixture
    let ctx = postForm fixture "/nyheter/slett/nytt" "/nyheter/slett/nytt" admin true []
    run ctx

    Assert.Equal(302, ctx.Response.StatusCode)
    Assert.Equal(0, articleCount fixture)

[<Fact>]
let ``Deleting an article without the token is rejected`` () =
    use fixture = new Fixture()
    addArticle fixture

    let ctx =
        postForm fixture "/nyheter/slett/nytt" "/nyheter/slett/nytt" admin false []

    ctx.Request.Headers.Authorization <- "Bearer SECRET"

    let error = Assert.ThrowsAny<exn>(fun () -> run ctx)

    Assert.Contains("Invalid antiforgery token. POST /nyheter/slett/nytt", string error)
    Assert.DoesNotContain("SECRET", string error)
    Assert.Equal(1, articleCount fixture)

[<Fact>]
let ``Deleting an article requires a role`` () =
    use fixture = new Fixture()
    addArticle fixture
    addPlayer fixture

    let asPlayer = fixture.Request("POST", "/nyheter/slett/nytt", "player@example.test")
    run asPlayer
    let anonymous = fixture.Request("POST", "/nyheter/slett/nytt")
    run anonymous

    Assert.Equal(403, asPlayer.Response.StatusCode)
    Assert.Equal(302, anonymous.Response.StatusCode)
    Assert.Equal(1, articleCount fixture)

[<Theory>]
[<InlineData("/om/endre")>]
[<InlineData("/støttespillere/endre")>]
let ``Editing a club page requires the token`` (path: string) =
    use fixture = new Fixture()

    let stored () =
        use db = fixture.Db()
        let c = db.Clubs.Single()

        if path = "/om/endre" then
            c.About
        else
            c.Sponsors

    let rejected = postForm fixture path path admin false [ "Value", "nytt" ]

    Assert.ThrowsAny<exn>(fun () -> run rejected)
    |> ignore

    Assert.NotEqual<string>("nytt", stored ())

    run (postForm fixture path path admin true [ "Value", "nytt" ])
    Assert.Equal("nytt", stored ())

[<Fact>]
let ``Creating and editing an article works with the token and not without it`` () =
    use fixture = new Fixture()

    let fields headline =
        [ "Headline", headline
          "Content", "tekst"
          "imageUrl", ""
          "id", string Guid.Empty ]

    let rejected =
        postForm fixture "/nyheter/ny" "/nyheter/ny" admin false (fields "Sak")

    Assert.ThrowsAny<exn>(fun () -> run rejected)
    |> ignore

    Assert.Equal(0, articleCount fixture)

    run (postForm fixture "/nyheter/ny" "/nyheter/ny" admin true (fields "Sak"))
    Assert.Equal(1, articleCount fixture)

    run (postForm fixture "/nyheter/endre/sak" "/nyheter/endre/sak" admin true (fields "Endret"))
    use db = fixture.Db()
    Assert.Equal("Endret", db.Articles.Single().Headline)

// Access requests

let private requestFields =
    [ "Fornavn", "Nils"
      "Etternavn", "Ny"
      "Mellomnavn", ""
      "FacebookId", "" ]

[<Fact>]
let ``Requesting access requires login`` () =
    use fixture = new Fixture()
    let ctx = fixture.Request("POST", "/blimed")
    run ctx

    Assert.Equal(302, ctx.Response.StatusCode)
    Assert.Equal("/konto/innlogging?returnUrl=%2Fblimed", string ctx.Response.Headers.Location)
    use db = fixture.Db()
    Assert.Equal(0, db.MemberRequests.Count())

[<Fact>]
let ``A logged in visitor can request access with the form`` () =
    use fixture = new Fixture()
    run (postForm fixture "/blimed" "/blimed" "new@example.test" true requestFields)

    use db = fixture.Db()
    Assert.Equal("new@example.test", db.MemberRequests.Single().Email)

// API verbs

let private addGameEvent (fixture: Fixture) =
    use db = fixture.Db()

    let game =
        Event(ClubId = clubId, TeamId = Nullable teamId, Type = 2, GameType = Nullable 1, Location = "x", DateTime = DateTime.Now)

    db.Events.Add(game) |> ignore
    let goal = GameEvent(Id = Guid.NewGuid(), GameId = game.Id)
    db.GameEvents.Add(goal) |> ignore
    db.SaveChanges() |> ignore
    game.Id, goal.Id

[<Fact>]
let ``A game event is deleted with POST only`` () =
    use fixture = new Fixture()
    let gameId, eventId = addGameEvent fixture
    let path = sprintf "/api/games/%O/events/%O/delete" gameId eventId

    let count () =
        use db = fixture.Db()
        db.GameEvents.Count()

    let get = fixture.Request("GET", path, admin)
    run get
    Assert.Equal(404, get.Response.StatusCode)
    Assert.Equal(1, count ())

    run (fixture.Request("POST", path, admin))
    Assert.Equal(0, count ())

[<Fact>]
let ``The score is set with PUT only`` () =
    use fixture = new Fixture()
    let gameId, _ = addGameEvent fixture

    let send method =
        let ctx = fixture.Request(method, sprintf "/api/games/%O/score/home" gameId, admin)
        ctx.Request.ContentType <- "application/json"
        ctx.Request.Body <- new MemoryStream(Encoding.UTF8.GetBytes """{"value":"3"}""")
        run ctx
        use db = fixture.Db()
        db.Events.Single().HomeScore

    Assert.False((send "GET").HasValue)
    Assert.False((send "POST").HasValue)
    Assert.Equal(Nullable 3, send "PUT")

// Club checks

let private otherClubId = Guid.NewGuid()
let private otherTeamId = Guid.NewGuid()

let private addOtherClub (fixture: Fixture) =
    use db = fixture.Db()

    db.Clubs.Add(Club(Id = otherClubId, ClubIdentifier = "other", ShortName = "O", Name = "Other", Logo = "logo"))
    |> ignore

    db.Teams.Add(Team(Id = otherTeamId, ClubId = otherClubId, ShortName = "B", Name = "B-lag"))
    |> ignore

    let game =
        Event(
            ClubId = otherClubId,
            TeamId = Nullable otherTeamId,
            Type = 2,
            GameType = Nullable 1,
            Location = "x",
            DateTime = DateTime(2025, 6, 1)
        )

    let stranger =
        Member(ClubId = otherClubId, FirstName = "Frank", LastName = "Fremmed")

    db.Events.Add(game) |> ignore
    db.Members.Add(stranger) |> ignore
    db.SaveChanges() |> ignore
    game.Id, stranger.Id

[<Fact>]
let ``Another club's squad is not found`` () =
    use fixture = new Fixture()
    let gameId, _ = addOtherClub fixture
    let ctx = fixture.Request("GET", sprintf "/api/games/%O/squad" gameId)
    run ctx

    Assert.Equal(404, ctx.Response.StatusCode)

[<Fact>]
let ``Attendance can't be registered for another club's member`` () =
    use fixture = new Fixture()
    let _, strangerId = addOtherClub fixture
    let gameId, _ = addGameEvent fixture
    use db = fixture.Db()

    let confirmed =
        MyTeam.Attendance.Api.confirmAttendance club.Id (gameId, strangerId) (fixture.Request("POST", "/")) { value = true }

    let victory =
        MyTeam.Attendance.Api.registerVictory club.Id (gameId, strangerId) (fixture.Request("POST", "/")) { value = true }

    Assert.True(confirmed.IsUnauthorized)
    Assert.True(victory.IsUnauthorized)
    Assert.Equal(0, db.EventAttendances.Count())

[<Fact>]
let ``A member can't be put on another club's team`` () =
    use fixture = new Fixture()
    addOtherClub fixture |> ignore

    let result =
        MyTeam.Members.Api.toggleTeam club.Id memberId (fixture.Request("PUT", "/")) { TeamId = otherTeamId }

    Assert.True(result.IsNotFound)
    use db = fixture.Db()
    Assert.Equal(0, db.MemberTeams.Count())

[<Fact>]
let ``Previous events default to this club's latest year`` () =
    use fixture = new Fixture()
    addOtherClub fixture |> ignore

    do
        use db = fixture.Db()

        db.Events.Add(Event(ClubId = clubId, Type = 1, Location = "x", DateTime = DateTime(2024, 6, 1)))
        |> ignore

        db.SaveChanges() |> ignore

    use db = fixture.Db()

    let user: User =
        { Id = memberId
          UserId = admin
          FacebookId = ""
          FirstName = "Ola"
          LastName = "Nordmann"
          UrlName = "ola"
          Image = ""
          Roles = [ Role.Admin ]
          TeamIds = []
          ProfileIsConfirmed = true }

    match MyTeam.Events.Api.listEvents club user (Client.Events.Previous None) db with
    | OkResult events -> Assert.Equal(2024, (Assert.Single events).DateTime.Year)
    | other -> failwithf "Unexpected %A" other

[<Fact>]
let ``Team insights without a 7 or 11 a side team are empty`` () =
    use fixture = new Fixture()
    let data = MyTeam.Players.MatchData.get (fixture.Request("GET", "/")) club

    Assert.True(
        (MyTeam.Players.InsightsQueries.get data memberId (MyTeam.Stats.Seven []))
            .IsNone
    )

// Logging

[<Fact>]
let ``Request descriptions hold no query strings or credentials`` () =
    let ctx = DefaultHttpContext()
    ctx.Request.Method <- "GET"
    ctx.Request.Path <- PathString "/x"
    ctx.Request.QueryString <- QueryString "?email=a@example.test"
    ctx.Request.Headers.["Referer"] <- "https://wamkam.no/konto/nullstill-passord?code=SECRET&email=a@example.test"
    ctx.Request.Headers.["User-Agent"] <- "agent"
    ctx.Request.Headers.Authorization <- "Bearer SECRET"
    ctx.Request.Headers.Cookie <- "_myt=SECRET"

    let text = MyTeam.Request.describe ctx

    Assert.Equal("GET /x. User-Agent: agent. Referer: https://wamkam.no/konto/nullstill-passord", text)

[<Fact>]
let ``An empty app secret verifies nothing`` () =
    let payload = base64Url (Encoding.UTF8.GetBytes """{"user_id":"1"}""")

    use hmac = new HMACSHA256(Array.empty<byte>)

    let signed =
        base64Url (hmac.ComputeHash(Encoding.UTF8.GetBytes payload))
        + "."
        + payload

    Assert.Equal(None, MyTeam.Account.RequestDeletion.parseSignedRequest "" signed)
    Assert.Equal(None, MyTeam.Account.RequestDeletion.parseSignedRequest null signed)

[<Fact>]
let ``The error handler logs no query strings`` () =
    use fixture = new Fixture()
    let ctx = fixture.Request("GET", "/konto/nullstill-passord")
    ctx.Request.Headers.Accept <- "application/json"
    ctx.Request.QueryString <- QueryString "?email=person@example.test&code=SECRET"
    ctx.Request.Headers.Referer <- "https://wamkam.no/konto/nullstill-passord?email=person@example.test&code=SECRET"

    let lines = List<string>()
    let next: HttpFunc = Some >> Task.FromResult

    (Server.ErrorHandling.errorHandler (Exception "Boom") (CapturingLogger lines)) next ctx
    |> Async.AwaitTask
    |> Async.RunSynchronously
    |> ignore

    let line = Assert.Single lines
    Assert.Contains("GET /konto/nullstill-passord", line)
    Assert.DoesNotContain("person@example.test", line)
    Assert.DoesNotContain("SECRET", line)
    Assert.Equal(500, ctx.Response.StatusCode)

// Expired sessions

[<Theory>]
[<InlineData("POST", "/api/fines")>]
[<InlineData("PUT", "/api/payments/information")>]
[<InlineData("DELETE", "/api/remedyrates/00000000-0000-0000-0000-000000000001")>]
[<InlineData("PUT", "/api/members/00000000-0000-0000-0000-000000000001/status")>]
[<InlineData("PUT", "/api/players/00000000-0000-0000-0000-000000000001")>]
[<InlineData("PUT", "/api/events/00000000-0000-0000-0000-000000000001/signup")>]
[<InlineData("PUT", "/api/events/00000000-0000-0000-0000-000000000001/signup/message")>]
[<InlineData("POST", "/api/games/00000000-0000-0000-0000-000000000001/gameplan")>]
[<InlineData("POST", "/api/attendance/00000000-0000-0000-0000-000000000001/registrer/00000000-0000-0000-0000-000000000002")>]
let ``The API answers 401, not a login redirect, when not logged in`` (method: string, path: string) =
    use fixture = new Fixture()
    let ctx = fixture.Request(method, path)

    run ctx

    Assert.Equal(401, ctx.Response.StatusCode)
    Assert.False(ctx.Response.Headers.ContainsKey "Location")

[<Theory>]
[<InlineData("/intern")>]
[<InlineData("/admin")>]
[<InlineData("/kamper/ny")>]
let ``Pages still redirect to the login page when not logged in`` (path: string) =
    use fixture = new Fixture()
    let ctx = fixture.Request("GET", path)

    run ctx

    Assert.Equal(302, ctx.Response.StatusCode)
    Assert.StartsWith("/konto/innlogging?returnUrl=", string ctx.Response.Headers.Location)

// Player insights

let private teammateId = Guid.NewGuid()

/// One played game, won 2-1 at home, where the teammate scored on the player's assist
let private addPlayedGame (fixture: Fixture) =
    use db = fixture.Db()
    let gameId = Guid.NewGuid()

    db.Members.Add(
        Member(Id = teammateId, ClubId = clubId, FirstName = "Kari", LastName = "Hansen", UrlName = "Kari-Hansen")
    )
    |> ignore

    db.Events.Add(
        Event(
            Id = gameId,
            ClubId = clubId,
            TeamId = Nullable teamId,
            Type = int MyTeam.Models.Enums.EventType.Kamp,
            GameType = Nullable 1,
            DateTime = DateTime.Now.AddDays(-7.0),
            Location = "Briskeby",
            IsHomeTeam = true,
            HomeScore = Nullable 2,
            AwayScore = Nullable 1
        )
    )
    |> ignore

    for id in [ memberId; teammateId ] do
        db.EventAttendances.Add(EventAttendance(Id = Guid.NewGuid(), EventId = gameId, MemberId = id, IsSelected = true))
        |> ignore

    db.GameEvents.Add(
        GameEvent(
            Id = Guid.NewGuid(),
            GameId = gameId,
            PlayerId = Nullable teammateId,
            AssistedById = Nullable memberId,
            Type = MyTeam.Models.Enums.GameEventType.Goal
        )
    )
    |> ignore

    db.SaveChanges() |> ignore

let private get (fixture: Fixture) path =
    let ctx = fixture.Request("GET", path)
    run ctx
    ctx.Response.StatusCode, body ctx

[<Fact>]
let ``Player insights show games and teammates`` () =
    use fixture = new Fixture()
    addPlayedGame fixture

    let status, html = get fixture "/spillere/vis/ola/innsikt"

    Assert.Equal(200, status)
    Assert.Contains("Kamper spilt", html)
    Assert.Contains("Kari Hansen", html)
    Assert.Contains("1–0–0", WebUtility.HtmlDecode html)
    Assert.Contains("Flest mål sammen", WebUtility.HtmlDecode html)

[<Fact>]
let ``Player insights don't exist for a player without games`` () =
    use fixture = new Fixture()

    let status, _ = get fixture "/spillere/vis/ola/innsikt"

    Assert.Equal(404, status)

[<Fact>]
let ``Player insights are served from the cache without reading the match data again`` () =
    use fixture = new Fixture()
    addPlayedGame fixture
    let _, first = get fixture "/spillere/vis/ola/innsikt"

    (use db = fixture.Db()
     db.GameEvents.RemoveRange(db.GameEvents)
     db.EventAttendances.RemoveRange(db.EventAttendances)
     db.SaveChanges() |> ignore)

    let status, second = get fixture "/spillere/vis/ola/innsikt"

    Assert.Equal(200, status)
    Assert.Contains("Assist til", first)
    Assert.Contains("Assist til", second)
    Assert.Contains("Kari Hansen", second)

[<Fact>]
let ``Player insights ignore the casing of the address`` () =
    use fixture = new Fixture()
    addPlayedGame fixture

    let status, _ = get fixture "/spillere/vis/Kari-Hansen/innsikt"

    Assert.Equal(200, status)

[<Fact>]
let ``Player insights leave out friendlies and training sessions`` () =
    use fixture = new Fixture()
    addPlayedGame fixture

    (use db = fixture.Db()

     for eventType, gameType in
         [ MyTeam.Models.Enums.EventType.Kamp, Nullable 0
           MyTeam.Models.Enums.EventType.Trening, Nullable() ] do
         let id = Guid.NewGuid()

         db.Events.Add(
             Event(
                 Id = id,
                 ClubId = clubId,
                 TeamId = Nullable teamId,
                 Type = int eventType,
                 GameType = gameType,
                 DateTime = DateTime.Now.AddDays(-3.0),
                 Location = "Briskeby",
                 HomeScore = Nullable 5,
                 AwayScore = Nullable 5
             )
         )
         |> ignore

         db.EventAttendances.Add(EventAttendance(Id = Guid.NewGuid(), EventId = id, MemberId = memberId, IsSelected = true))
         |> ignore

         db.GameEvents.Add(
             GameEvent(
                 Id = Guid.NewGuid(),
                 GameId = id,
                 PlayerId = Nullable memberId,
                 Type = MyTeam.Models.Enums.GameEventType.Goal
             )
         )
         |> ignore

     db.SaveChanges() |> ignore)

    let data = MyTeam.Players.MatchData.get (fixture.Request("GET", "/")) club

    match MyTeam.Players.InsightsQueries.get data memberId (MyTeam.Stats.Team club.Teams.Head) with
    | None -> failwith "Expected insights"
    | Some insights ->
        Assert.Equal(1, insights.Games)
        Assert.Equal(1, insights.Wins)
        Assert.Equal(0, insights.Goals)
        Assert.Equal(1, insights.Assists)
        let partner = Assert.Single insights.MostGoalsWith
        Assert.Equal((1, 0, 1), (partner.AssistsTo, partner.AssistsFrom, partner.Goals))

[<Fact>]
let ``Win rates with teammates need a share of the player's games`` () =
    let createMember name : Member =
        { Id = Guid.NewGuid()
          FacebookId = ""
          FirstName = name
          MiddleName = ""
          LastName = ""
          UrlName = name
          Image = ""
          Status = Aktiv }

    let player, often, rarely = createMember "player", createMember "often", createMember "rarely"

    // 100 games, where the first 9 are won
    let games: MyTeam.Players.Game list =
        [ for i in 1..100 ->
              { Id = Guid.NewGuid()
                TeamId = teamId
                IsHomeTeam = false
                HomeScore = Nullable 1
                AwayScore = Nullable(if i <= 9 then 2 else 1) } ]

    let data: MyTeam.Players.MatchData =
        { Members = [ player; often; rarely ]
          GamesByPlayer = Map [ player.Id, games ]
          PlayersByGame =
            games
            |> List.mapi (fun i game ->
                game.Id,
                [ player.Id
                  if i < 9 then rarely.Id
                  if i < 20 then often.Id ])
            |> Map.ofList
          GoalsByGame = Map.empty }

    match MyTeam.Players.InsightsQueries.get data player.Id (MyTeam.Stats.Team club.Teams.Head) with
    | None -> failwith "Expected insights"
    | Some insights ->
        Assert.Equal((9, 91, 0), (insights.Wins, insights.Draws, insights.Losses))
        Assert.Equal(10, insights.MinGamesTogether)
        Assert.Equal("often", (Assert.Single insights.HighestWinRate).UrlName)
        Assert.Equal(45.0, insights.HighestWinRate.Head.WinRate, 6)
        Assert.Empty insights.LowestWinRate
