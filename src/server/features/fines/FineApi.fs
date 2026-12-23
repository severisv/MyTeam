module Server.Features.Fines.Api

open MyTeam
open MyTeam.Models.Domain
open Shared
open Shared.Components.Input
open Shared.Domain
open Shared.Features.Fines.Common
open Client.Fines.Add
open Client.Fines.AddPayment
open Strings

let listRemedyRates (club: Club) (db: Database) =
    let (ClubId clubId) = club.Id
    query {
        for rate in db.RemedyRates do
            where (rate.ClubId = clubId && rate.IsDeleted = false)
            select (rate.Id, rate.Name, rate.Rate, rate.Description)
    }
    |> Seq.toList
    |> List.map (fun (id, name, amount, description) ->
        { Id = id
          Amount = amount
          Name = !!name
          Description = !!description })
    |> List.sortBy (fun r -> r.Name)


let add (club: Club) (ctx: HttpContext) (model: AddFine) =
    let db = ctx.Database
    let (ClubId clubId) = club.Id
    let rateExists =
        query {
            for rate in db.RemedyRates do
                where (
                    rate.Id = model.RateId
                    && rate.ClubId = clubId
                    && rate.IsDeleted = false
                )

                select rate.Id
        }
        |> Seq.toList
        |> List.isEmpty
        |> not

    query {
        for memb in db.Members do
            where (clubId = memb.ClubId && memb.Id = model.MemberId)
            select (memb.Id)
    }
    |> Seq.toList
    |> List.tryHead
    |> function
    | Some _ when rateExists ->
        let fine =
            Fine
                (MemberId = model.MemberId,
                 RemedyRateId = model.RateId,
                 Amount = model.Amount,
                 Issued = model.Date,
                 Comment = model.Comment,
                 RateName = model.RateName)

        db.Fines.Add(fine) |> ignore
        db.SaveChanges() |> ignore
        OkResult { model with Id = Some fine.Id }
    | _ -> Unauthorized

let delete (club: Club) fineId (db: Database) =
    let (ClubId clubId) = club.Id
    query {
        for fine in db.Fines do
            where (fine.Id = fineId && fine.Rate.ClubId = clubId)
            select fine
    }
    |> Seq.tryHead
    |> function
    | None -> NotFound
    | Some fine ->
        db.Fines.Remove(fine) |> ignore
        db.SaveChanges() |> ignore
        OkResult()

let addRemedyRate (club: Club) (ctx: HttpContext) (model: RemedyRate) =
    let db = ctx.Database
    let (ClubId clubId) = club.Id

    let rate =
        RemedyRate(Name = model.Name, Description = model.Description, Rate = model.Amount, ClubId = clubId)

    db.RemedyRates.Add(rate) |> ignore
    db.SaveChanges() |> ignore
    OkResult { model with Id = rate.Id }

let updateRemedyRate (club: Club) (ctx: HttpContext) (model: RemedyRate) =
    let db = ctx.Database
    let (ClubId clubId) = club.Id
    query {
        for rate in db.RemedyRates do
            where (
                rate.Id = model.Id
                && rate.ClubId = clubId
                && rate.IsDeleted = false
            )

            select rate
    }
    |> Seq.tryHead
    |> function
    | Some rate ->
        rate.Description <- model.Description
        rate.Name <- model.Name
        rate.Rate <- model.Amount
        db.SaveChanges() |> ignore
        OkResult model
    | None -> NotFound



let deleteRemedyRate (club: Club) fineId (db: Database) =
    let (ClubId clubId) = club.Id
    query {
        for rate in db.RemedyRates do
            where (rate.Id = fineId && rate.ClubId = clubId)
            select rate
    }
    |> Seq.tryHead
    |> function
    | None -> NotFound
    | Some rate ->
        // Soft delete: a hard delete cascades to every fine given on the rate
        rate.IsDeleted <- true
        db.SaveChanges() |> ignore
        OkResult()



let addPayment (club: Club) (ctx: HttpContext) (model: AddPayment) =
    let db = ctx.Database
    let (ClubId clubId) = club.Id
    query {
        for memb in db.Members do
            where (clubId = memb.ClubId && memb.Id = model.MemberId)
            select (memb.Id)
    }
    |> Seq.toList
    |> List.tryHead
    |> function
    | Some _ ->
        let payment =
            Payment
                (MemberId = model.MemberId,
                 Amount = model.Amount,
                 TimeStamp = model.Date,
                 Comment = model.Comment,
                 ClubId = clubId)

        db.Payments.Add(payment) |> ignore
        db.SaveChanges() |> ignore
        OkResult { model with Id = Some payment.Id }
    | None -> Unauthorized

let deletePayment (club: Club) paymentId (db: Database) =
    let (ClubId clubId) = club.Id
    query {
        for payment in db.Payments do
            where (payment.Id = paymentId && payment.ClubId = clubId)
            select payment
    }
    |> Seq.tryHead
    |> function
    | None -> NotFound
    | Some payment ->
        db.Payments.Remove(payment) |> ignore
        db.SaveChanges() |> ignore
        OkResult()


let setPaymentInformation (club: Club) (ctx: HttpContext) (model: StringPayload) =
    let (ClubId clubId) = club.Id
    let db = ctx.Database

    let paymentInformation =
        query {
            for pi in db.PaymentInformation do
                where (pi.ClubId = clubId)
                select pi
        }
        |> Seq.tryHead
        |> Option.defaultWith (fun () ->
            let created = PaymentInformation(ClubId = clubId)
            db.PaymentInformation.Add(created) |> ignore
            created)

    paymentInformation.Info <- model.Value
    db.SaveChanges() |> ignore
    OkResult()
