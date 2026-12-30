module MyTeam.News.Pages.Components

open Giraffe.ViewEngine
open MyTeam
open Shared
open Shared.Domain
open Shared.Domain.Members
open MyTeam.News
open MyTeam.Views
open Server.Common.News
open MyTeam.Views.BaseComponents

let articleUrl (article: Article) = sprintf "/nyheter/vis/%O" article.Name

let newArticleButton (user: User option) =
    user
    => (fun user ->
        if
            user.IsInRole [
                Role.Admin
                Role.Skribent
                Role.Trener
            ] then
            a [ _href "/nyheter/ny"
                _class "btn btn-primary latestNews-new" ] [
                i [ _class "fa fa-plus" ] []
                encodedText " Skriv ny artikkel"
            ]
        else
            empty)

let private shortDate (date: System.DateTime) =
    let format =
        if date.Year = System.DateTime.Now.Year then
            "d. MMM"
        else
            "d. MMM yyyy"

    date.ToString(format, System.Globalization.CultureInfo.CurrentCulture)

let private thumbnail ctx =
    Images.getArticle
        ctx
        (fun o ->
            { o with
                Format = Some Jpg
                Quality = 85
                Width = Some 480
                Height = Some 240 })

/// The newest articles. The article being read, if any, is highlighted.
let private latestNews (ctx: HttpContext) (club: Club) currentArticle top bottom =
    let articles =
        Queries.listArticles ctx.Database club.Id { Skip = 0; Take = 6 }

    block [ _class "latestNews" ] [
        top
        ul [ _class "nav nav-list" ] [
            li [ _class "nav-header" ] [
                encodedText "Siste nyheter"
            ]
            yield!
                articles.Items
                |> List.map (fun article ->
                    let isCurrent = currentArticle = Some article.Name

                    li [] [
                        a [ _href <| articleUrl article
                            _class (isCurrent =? ("latestNews-item active", "latestNews-item"))
                            if isCurrent then
                                attr "aria-current" "page" ] [
                            img [ _src <| thumbnail ctx article.Image
                                  _alt ""
                                  attr "loading" "lazy" ]
                            div [ _class "latestNews-headline" ] [
                                encodedText article.Headline
                            ]
                            div [ _class "latestNews-date" ] [
                                encodedText <| shortDate article.Published
                            ]
                        ]
                    ])
        ]
        bottom
    ]

/// For the news front page, which already lists every article
let frontPageSidebar ctx club user =
    latestNews ctx club None (newArticleButton user) empty

let articleSidebar ctx club currentArticle =
    latestNews
        ctx
        club
        currentArticle
        empty
        (a [ _href "/"
             _class "underline link-blue latestNews-all" ] [
            encodedText "Se alle nyheter"
         ])

let tinyMceScripts =
    let elementId = ".tinymce"

    [ script [ _type "text/javascript"
               _src "/compiled/lib/tinymce/tinymce.min.js" ] []
      script [ _type "text/javascript" ] [
          rawText
          <| sprintf
              "tinymce.init({
                height: '480',
                selector: '%s',
                license_key: 'gpl',
                plugins: [
                    'image',
                    'link',
                    'media',
                    'code',
                    'lists'
                ],
                toolbar: 'undo redo | styleselect | bold italic | alignleft aligncenter alignright alignjustify | bullist numlist outdent indent | link image media | ',
            });"
              elementId
      ] ]
