// Cases run twice by verify.mjs: against the source and against the minified bundle.
// `m` holds the module namespaces. Each case returns any value; the two results must be equal.

export async function run(m) {
    const results = [];
    const { List, Array: Arr, Seq, Map: FMap, Set: FSet, String: Str, Date: FDate, Util, Reflection } = m;

    const test = (name, fn, expected) => {
        try {
            const value = stringify(fn());
            if (expected !== undefined && value !== stringify(expected))
                results.push({ name, value: `expected ${stringify(expected)}, got ${value}`, error: true });
            else results.push({ name, value });
        } catch (e) {
            results.push({ name, value: `throws ${e.message}`, error: true });
        }
    };

    // As `test`, for cases that return a promise. The console is silenced, as failed saves are logged.
    const testAsync = async (name, fn, expected) => {
        const log = console.error;
        console.error = () => {};
        try {
            const value = await fn();
            test(name, () => value, expected);
        } catch (e) {
            results.push({ name, value: `throws ${e.message}`, error: true });
        } finally {
            console.error = log;
        }
    };

    const comparer = { Compare: (a, b) => Util.compare(a, b) };
    const equality = { Equals: (a, b) => Util.equals(a, b), GetHashCode: x => Util.structuralHash(x) };
    const adder = { GetZero: () => 0, Add: (a, b) => a + b };
    const even = x => x % 2 === 0;
    const double = x => x * 2;

    const numbers = [5, 3, 9, 1, 7, 3, 8];
    const list = () => List.ofArray(numbers.slice());
    const indexes = [0, 1, 2, 3, 4, 5, 6];

    // Collections
    test("List.item", () => indexes.map(i => List.item(i, list())), numbers);
    test("List.tryItem", () => [...indexes, 7].map(i => List.tryItem(i, list())));
    test("Array.item", () => indexes.map(i => Arr.item(i, numbers.slice())), numbers);
    test("Array.tryItem", () => [...indexes, 7].map(i => Arr.tryItem(i, numbers.slice())));
    test("Seq.item", () => indexes.map(i => Seq.item(i, list())), numbers);
    test("Seq.tryItem", () => [...indexes, 7].map(i => Seq.tryItem(i, list())));

    for (const [name, collection, make] of [
        ["List", List, list],
        ["Array", Arr, () => numbers.slice()],
        ["Seq", Seq, list]
    ]) {
        test(`${name}.map`, () => collection.map(double, make()));
        test(`${name}.mapIndexed`, () => collection.mapIndexed((i, x) => i * 100 + x, make()));
        test(`${name}.filter`, () => collection.filter(even, make()));
        test(`${name}.fold`, () => collection.fold((a, x) => a * 10 + x, 0, make()));
        test(`${name}.foldBack`, () => collection.foldBack((x, a) => a * 10 + x, make(), 0));
        test(`${name}.scan`, () => collection.scan((a, x) => a + x, 0, make()));
        test(`${name}.reduce`, () => collection.reduce((a, x) => a * 10 + x, make()));
        test(`${name}.head/last`, () => [collection.head(make()), collection.last(make())]);
        test(`${name}.find`, () => [collection.find(even, make()), collection.findIndex(even, make())]);
        test(`${name}.tryFind`, () => [collection.tryFind(x => x > 100, make()), collection.tryFindIndex(x => x === 9, make())]);
        test(`${name}.exists/forAll`, () => [collection.exists(even, make()), collection.forAll(even, make())]);
        test(`${name}.take/skip`, () => [collection.take(3, make()), collection.skip(3, make())]);
        test(`${name}.takeWhile`, () => collection.takeWhile(x => x > 1, make()));
        test(`${name}.sortWith`, () => collection.sortWith((a, b) => a - b, make()));
        test(`${name}.sortBy`, () => collection.sortBy(x => -x, make(), comparer));
        test(`${name}.sumBy`, () => collection.sumBy(double, make(), adder));
        test(`${name}.maxBy/minBy`, () => [collection.maxBy(x => x, make(), comparer), collection.minBy(x => x, make(), comparer)]);
        test(`${name}.pairwise`, () => collection.pairwise(make()));
        test(`${name}.windowed`, () => collection.windowed(3, make()));
        test(`${name}.collect`, () => collection.collect(x => (name === "Array" ? [x, x] : List.ofArray([x, x])), make()));
        test(`${name}.zip`, () => collection.zip(make(), make()));
    }
    test("List.reverse/append", () => [List.reverse(list()), List.append(list(), list())]);
    test("List.indexed/choose", () => [List.indexed(list()), List.choose(x => (even(x) ? x : undefined), list())]);
    test("List.contains", () => [List.contains(9, list(), equality), List.contains(10, list(), equality)]);
    test("List.distinct length", () => List.length(List.sortWith((a, b) => a - b, list())));

    const pairs = () => List.ofArray(numbers.map((n, i) => [n, `v${i}`]));
    const map = () => FMap.ofList(pairs(), comparer);
    test("Map.toList", () => FMap.toList(map()));
    test("Map.find/tryFind", () => [FMap.find(9, map()), FMap.tryFind(8, map()), FMap.tryFind(100, map())]);
    test("Map.add/remove", () => [FMap.toList(FMap.add(4, "new", map())), FMap.toList(FMap.remove(3, map()))]);
    test("Map.filter/fold", () => [FMap.toList(FMap.filter((k, _) => even(k), map())), FMap.fold((a, k, v) => a + k + v, "", map())]);
    test("Map.containsKey", () => indexes.map(i => FMap.containsKey(i, map())));

    const set = () => FSet.ofList(list(), comparer);
    const other = () => FSet.ofList(List.ofArray([2, 3, 4, 5]), comparer);
    test("Set.toList", () => FSet.toList(set()));
    test("Set.union", () => FSet.toList(FSet.union(set(), other())));
    test("Set.difference", () => FSet.toList(FSet.difference(set(), other())));
    test("Set.intersect", () => FSet.toList(FSet.intersect(set(), other())));
    test("Set.add/remove/contains", () => [FSet.toList(FSet.add(4, set())), FSet.toList(FSet.remove(5, set())), indexes.map(i => FSet.contains(i, set()))]);

    test("String.join/split", () => [Str.join(", ", list()), Str.split("a, b,,c", [","], undefined, 0)]);
    test("String.printf", () => Str.toText(Str.printf("%02i.%02i.%04i %s %.2f %A"))(3)(4)(2026)("x")(1.5)(7));
    test("String.pad/replace", () => [Str.padLeft("7", 3, "0"), Str.padRight("7", 3, "0"), Str.replace("a-b-c", "-", "_")]);
    test("String.format", () => Str.format("{0:00}-{1}", 5, "y"));

    // The app's own formatting, for every month and weekday
    const appDate = m["util/Date"];
    const months = ["januar", "februar", "mars", "april", "mai", "juni", "juli", "august", "september", "oktober", "november", "desember"];
    const days = ["søn", "man", "tir", "ons", "tor", "fre", "lør"];
    months.forEach((month, i) => {
        const date = () => FDate.create(2026, i + 1, 15, 13, 5, 0, 0, 2);
        const weekday = days[new globalThis.Date(2026, i, 15).getDay()];
        test(`Date.format ${month}`, () => appDate.format(date()), `${weekday}. 15 ${month}`);
        test(`Date.formatLong/Short/Time ${month}`, () => [appDate.formatLong(date()), appDate.formatShort(date()), appDate.formatTime(date())]);
    });
    days.forEach((day, i) => {
        // 1 February 2026 is a Sunday
        test(`Date.format ${day}`, () => appDate.format(FDate.create(2026, 2, 1 + i, 12, 0, 0, 0, 2)), `${day}. ${1 + i} februar`);
    });
    test("Date.tryParse", () => ["2026-03-04", "04.03.2026", "x"].map(s => appDate.tryParse(s)));
    test("Date.tryParseTime", () => ["00:00", "23:59", "12:60", "24:00", "x"].map(s => appDate.tryParseTime(s)));

    const strings = m["util/Strings"];
    test("Strings", () => [
        strings.split(" ", "a b c"),
        strings.truncate(3, "abcdef"),
        strings.removeAllWhitespaces(" a  b "),
        strings.removeDoubleWhitespaces("a    b"),
        strings.replace("a", "o", "banana"),
        strings.asOption(" "),
        strings.asOption("x"),
        strings.defaultValue(null)
    ]);
    test("Number", () => ["1", "12", "a", ""].map(s => [m["util/Number"].tryParse(s), m["util/Number"].isNumber(s)]));
    test("List.toggle", () => [m["util/List"].toggle(3, list()), m["util/List"].toggle(4, list())]);

    const members = m["domain/Members"];
    test("PlayerStatus", () => [0, 1, 2, 3].map(i => members.PlayerStatusModule_toInt(members.PlayerStatusModule_fromInt(i))));
    const events = m["domain/Events"];
    test("EventType/GameType", () => [
        [0, 1, 2].map(i => events.Events_eventTypeToInt(events.Events_eventTypeFromInt(i))),
        [0, 1, 2].map(i => events.Events_gameTypeToInt(events.Events_gameTypeFromInt(i)))
    ]);

    // Why a save failed
    const saveError = m["util/SaveError"];
    const invalid = "Kunne ikke lagre. Sjekk at feltene er riktig utfylt.";
    const serverError = "Noe gikk galt på serveren. Prøv igjen senere.";
    const noAccess = "Du har ikke tilgang til å gjøre dette.";
    const loggedOut = "Du er logget ut. Logg inn på nytt og prøv igjen.";
    for (const [name, status, body, expected] of [
        ["validation", 400, '[{"Name":"a","Errors":["Kort kan ikke ha assist"]}]', "Kort kan ikke ha assist"],
        ["validation camelCase", 400, '[{"name":"a","errors":["Én","To"]},{"name":"b","errors":["Én"]}]', "Én. To"],
        ["validation empty", 400, "[]", invalid],
        ["400 without validation errors", 400, "System.Exception: secret", invalid],
        ["401", 401, "", loggedOut],
        ["403", 403, '"Ingen tilgang"', noAccess],
        ["404", 404, '"404"', "Fant ikke det du prøvde å endre. Last siden på nytt."],
        ["500 hides exception", 500, '["secret message","System.Exception: secret"]', serverError],
        ["503", 503, "<html>secret</html>", serverError],
        ["other", 409, "secret", "Noe gikk galt. Prøv igjen."]
    ])
        test(`SaveError ${name}`, () => saveError.describe(status, body), expected);
    test("SaveError login redirect", () => [
        saveError.isLoginRedirect(true, "https://x.test/konto/innlogging?returnUrl=%2Fapi"),
        saveError.isLoginRedirect(true, "https://x.test/spillere"),
        saveError.isLoginRedirect(false, "https://x.test/konto/innlogging")
    ], [true, false, false]);

    // The text for an empty event list
    const eventList = m["features/events/EventsList"];
    const eventTypes = m["features/events/Types"];
    const unionCase = (typeName, caseName, ...fields) => {
        const cases = Reflection.getUnionCases(eventTypes[`${typeName}_$reflection`]());
        return Reflection.makeUnion(cases.find(c => c.name === caseName), fields);
    };
    const fetchState = caseName => {
        const cases = Reflection.getUnionCases(eventList.FetchMoreState_$reflection());
        return Reflection.makeUnion(cases.find(c => c.name === caseName), caseName === "Error" ? ["x"] : []);
    };
    const upcoming = () => unionCase("Period", "Upcoming", unionCase("SubPeriod", "NearFuture"));
    const previous = () => unionCase("Period", "Previous", 2001);
    test("EventsList.emptyMessage", () => [
        eventList.emptyMessage(upcoming(), false, fetchState("Unfetched"), List.ofArray([])),
        eventList.emptyMessage(upcoming(), true, fetchState("Unfetched"), List.ofArray([])),
        eventList.emptyMessage(upcoming(), true, fetchState("Fetching"), List.ofArray([])),
        eventList.emptyMessage(upcoming(), true, fetchState("Success"), List.ofArray([])),
        eventList.emptyMessage(upcoming(), true, fetchState("Error"), List.ofArray([])),
        eventList.emptyMessage(previous(), false, fetchState("Unfetched"), List.ofArray([])),
        eventList.emptyMessage(upcoming(), false, fetchState("Unfetched"), List.ofArray([1]))
    ], [
        "Ingen kommende arrangementer",
        "Ingen arrangementer de neste 14 dagene",
        undefined,
        "Ingen kommende arrangementer",
        undefined,
        "Ingen tidligere arrangementer",
        undefined
    ]);

    // Components: build a model from its type, send it through Thoth like the server does, render it
    const render = element => m.ReactServer.renderToString(element);
    const createElement = m.React.createElement;
    const byCall = (component, model) => component(model);
    const byProps = (component, model) => createElement(component, model);
    const byChildren = (component, model) => component(model, []);
    const byOfType = (component, model) => component(model)([]);

    const randomGuid = /[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}/g;

    for (const [file, component, model, create] of [
        ["features/admin/AddPlayers", "element", "Model", byCall],
        ["features/admin/ManagePlayers", "ManagePlayers", "Props", byProps],
        ["features/events/EventsList", "EventsList", "Model", byCall],
        ["features/fines/FineList", "element", "ListModel", byChildren],
        ["features/fines/Payments", "element", "PaymentsModel", byChildren],
        ["features/fines/RemedyRates", "element", "RemedyRatesModel", byChildren],
        ["features/gameplan/GamePlan", "element", "Model", byOfType],
        ["features/games/GameForm", "element", "Props", byCall],
        ["features/games/SelectSquad", "element", "Model", byOfType],
        ["features/games/gameevents/EditGameEvents", "EditGameEvents", "Props", byProps],
        ["features/games/gameevents/ListGameEvents", "ListGameEvents", "Props", byProps],
        ["features/players/PlayerForm", "element", "Props", byCall],
        ["features/players/PlayerStats", "element", "Props", byCall],
        ["features/table/Create", "CreateTable", "CreateModel", byProps],
        ["features/table/Edit", "element", "EditModel", byOfType],
        ["features/training/TrainingForm", "element", "Props", byCall]
    ]) {
        for (const seed of [0, 1, 2]) {
            test(`render ${file} #${seed}`, () => {
                const type = m[file][`${model}_$reflection`]();
                const value = sample(m, type, { n: seed }, 0);
                const json = m.Encode.toString(0, m.Encode.Auto_generateBoxedEncoder_437914C6(type)(value));
                const decoder = Util.uncurry2(m.Decode.Auto_generateBoxedDecoder_Z6670B51(type));
                const decoded = m.Decode.fromString(decoder, json);
                if (decoded.tag !== 0) throw new Error(`decode: ${decoded.fields[0]}`);
                // Components make up random ids for their DOM elements
                const html = render(create(m[file][component], decoded.fields[0]));
                return [json, html.replace(randomGuid, "guid")];
            });
        }
    }

    // Only a confirmed save counts as one
    const save = m["util/Save"];
    const response = (status, body = "", extra = {}) => ({
        status,
        ok: status >= 200 && status < 300,
        statusText: "",
        redirected: false,
        url: "https://x.test/api/thing",
        text: () => Promise.resolve(body),
        ...extra
    });
    const outcome = result =>
        result.tag === 0 ? "saved" : [result.fields[0].Status, result.fields[0].Message];
    const noConnection = "Fikk ikke kontakt med serveren. Sjekk nettforbindelsen og prøv igjen.";
    const loginPage = { redirected: true, url: "https://x.test/konto/innlogging?returnUrl=%2Fapi" };

    for (const [name, send, expected] of [
        ["ok", () => Promise.resolve(response(200)), "saved"],
        ["login redirect", () => Promise.resolve(response(200, "<html>", loginPage)), [200, loggedOut]],
        ["401", () => Promise.resolve(response(401)), [401, loggedOut]],
        ["403", () => Promise.resolve(response(403)), [403, noAccess]],
        ["400", () => Promise.resolve(response(400, '[{"Name":"a","Errors":["Kort kan ikke ha assist"]}]')), [400, "Kort kan ikke ha assist"]],
        ["500", () => Promise.resolve(response(500, "secret")), [500, "Noe gikk galt på serveren. Prøv igjen senere."]],
        ["no network", () => Promise.reject(new TypeError("Failed to fetch")), [0, noConnection]],
        ["payload that can't be sent", () => { throw new Error("encode"); }, [0, "Noe gikk galt. Prøv igjen."]]
    ])
        await testAsync(`Save.run ${name}`, async () => outcome(await save.run(send)), expected);

    // Saves of one thing are sent in order, and a late answer says it is no longer the latest
    const member = prefix => save[Object.keys(save).find(n => n.startsWith(prefix))];
    const settle = () => new Promise(resolve => setTimeout(resolve, 5));
    const scripted = () => {
        const sent = [];
        const request = name => () => new Promise(resolve => sent.push({ name, answer: status => resolve(response(status)) }));
        return { sent, request };
    };

    await testAsync("Save.Queue.Replace", async () => {
        const queue = member("Queue_$ctor")();
        const { sent, request } = scripted();
        const seen = [];
        const replace = name =>
            member("Queue__Replace")(queue, request(name), (result, isLatest) => seen.push([name, result.tag === 0, isLatest]));
        replace("first");
        await settle();
        replace("second");
        replace("third");
        await settle();
        const whileFirstPending = sent.map(s => s.name);
        sent[0].answer(200);
        await settle();
        sent[1].answer(500);
        await settle();
        return [whileFirstPending, sent.map(s => s.name), seen];
    }, [["first"], ["first", "third"], [["first", true, false], ["third", false, true]]]);

    await testAsync("Save.Queue.Add", async () => {
        const queue = member("Queue_$ctor")();
        const { sent, request } = scripted();
        const seen = [];
        for (const name of ["first", "second"])
            member("Queue__Add")(queue, request(name), result => seen.push([name, result.tag === 0]));
        await settle();
        const whileFirstPending = sent.map(s => s.name);
        sent[0].answer(500);
        await settle();
        sent[1].answer(200);
        await settle();
        return [whileFirstPending, seen];
    }, [["first"], [["first", false], ["second", true]]]);

    // What the user sees when something was not saved
    const status = m["components/client/SaveStatus"];
    test("SaveStatus.fieldError", () => [
        render(status.fieldError("", () => {}, loggedOut)),
        render(status.fieldError("", undefined, noAccess)),
        status.fieldError("", undefined, undefined) === null || render(status.fieldError("", undefined, undefined)) === ""
    ]);
    test("SaveStatus.banner", () => render(status.banner("Navn", noConnection, "Lukk", () => {})));

    // Tables: each cell must get its own column's attributes
    const tables = m["components/Tables"];
    test("Tables.table", () => {
        const column = name => tables.col(List.ofArray([]), List.ofArray([name]));
        const row = tables.tableRow(List.ofArray([]), List.ofArray(["a", "b", "c"]));
        return render(tables.table(List.ofArray([]), List.ofArray([column("x"), column("y"), column("z")]), List.ofArray([row, row])));
    });

    return results;
}

// A value of an F# type, described by Fable's reflection info. `state.n` varies the content.
function sample(m, type, state, depth) {
    const { Reflection, List, Date: FDate } = m;
    const name = type.fullname;
    const next = () => state.n++;
    const inner = t => sample(m, t, state, depth + 1);
    // The game plan needs a name, or none, for each of 11 positions
    const length = type.generics?.[0]?.fullname.startsWith("Microsoft.FSharp.Core.FSharpOption") ? 11 : 3;
    const items = () => (depth > 7 ? [] : globalThis.Array.from({ length }, () => inner(type.generics[0])));

    if (name === "System.String") return `s${next() % 20}`;
    if (name === "System.Boolean") return next() % 2 === 0;
    if (["System.Int32", "System.Int16", "System.Byte", "System.Double", "System.Decimal"].includes(name)) return next() % 12;
    if (name === "System.DateTime") {
        const n = next();
        return FDate.create(2026, 1 + (n % 12), 1 + (n % 28), n % 24, n % 60, 0, 0, 1);
    }
    if (name === "System.TimeSpan") return 3600000 * (next() % 5);
    if (name === "System.Guid") return `00000000-0000-0000-0000-${String(next()).padStart(12, "0")}`;
    if (name.startsWith("Microsoft.FSharp.Core.FSharpOption")) return depth > 7 || next() % 3 === 0 ? undefined : inner(type.generics[0]);
    if (name.startsWith("Microsoft.FSharp.Collections.FSharpList")) return List.ofArray(items());
    if (Reflection.isArray(type)) {
        return depth > 7 ? [] : [0, 1, 2].map(() => inner(Reflection.getElementType(type)));
    }
    if (Reflection.isTuple(type)) return Reflection.getTupleElements(type).map(inner);
    if (Reflection.isRecord(type))
        return Reflection.makeRecord(type, Reflection.getRecordElements(type).map(field => inner(field[1])));
    if (Reflection.isUnion(type)) {
        const cases = Reflection.getUnionCases(type);
        const chosen = cases[next() % cases.length];
        return Reflection.makeUnion(chosen, chosen.fields.map(field => inner(field[1])));
    }
    throw new Error(`No sample for type ${name}`);
}

// Stable text form of F# values, so results from two copies of the library can be compared
function stringify(value) {
    return JSON.stringify(plain(value)) ?? "undefined";
}

function plain(value) {
    if (value === undefined) return "(none)";
    if (value === null || typeof value !== "object") return typeof value === "function" ? "(function)" : value;
    if (value instanceof Date) return `date ${value.getTime()} ${value.kind}`;
    if (typeof value[Symbol.iterator] === "function") return Array.from(value, plain);
    return Object.fromEntries(Object.entries(value).map(([key, v]) => [key, plain(v)]));
}
