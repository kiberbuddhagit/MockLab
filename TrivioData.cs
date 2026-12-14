using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

partial class Trivio
{
    sealed class BusinessError(string code, string message) : Exception(message)
    {
        public string Code => code;
    }
    readonly Dictionary<int, JsonObject> groups = new(), documents = new(), orders = new(), analytics = new(), schemes = new();
    readonly Dictionary<int, HashSet<int>> passengers = new();
    readonly Dictionary<int, JsonObject> cards = new(), assignments = new();
    public IProvider Copy()
    {
        var copy = new Trivio { sequence = sequence };
        foreach (var pair in Sessions) copy.Sessions[pair.Key] = pair.Value;
        foreach (var pair in passengers) copy.passengers[pair.Key] = [.. pair.Value];
        foreach (var (table, target) in new[]{(users,copy.users),(groups,copy.groups),(documents,copy.documents),
            (orders,copy.orders),(analytics,copy.analytics),(schemes,copy.schemes),(cards,copy.cards),(assignments,copy.assignments)})
            foreach (var pair in table) target[pair.Key] = pair.Value.DeepClone().AsObject();
        return copy;
    }

    static int Number(JsonNode? n, int fallback = 0) => int.TryParse(n?.ToString(), out var i) ? i : fallback;
    static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
    static JsonObject Field(string name, JsonNode? value) => new() { [name] = value?.DeepClone() };
    static JsonArray Rows(IEnumerable<JsonObject> rows) => new(rows.Select(x => x.DeepClone()).ToArray());
    static JsonObject Find(Dictionary<int, JsonObject> table, int id, string entity) =>
        table.GetValueOrDefault(id) ?? throw new BusinessError(entity + "_NOT_FOUND", $"{entity} #{id} не найден");
    static JsonObject Required(JsonNode? value, string name) => value as JsonObject ??
        throw new BusinessError("BAD_PARAMS", "Ожидается объект " + name);
    static JsonObject ConvertFields(JsonObject p)
    {
        var result = new JsonObject();
        foreach (var pair in p.Where(x => x.Key != "sessionId"))
            result[Regex.Replace(pair.Key, "[A-Z]", "_$0").ToLowerInvariant()] = pair.Value?.DeepClone();
        return result;
    }
    static JsonObject Put(Dictionary<int, JsonObject> table, JsonObject row, string field, string entity, int floor = 0)
    {
        var id = Number(row[field], row[field] == null ? 0 : -1);
        if (id != 0) Find(table, id, entity);
        else id = checked(Math.Max(table.Keys.DefaultIfEmpty().Max(), floor) + 1);
        var saved = row.DeepClone().AsObject();
        saved[field] = id;
        table[id] = saved;
        return saved;
    }

    JsonObject SaveUser(JsonObject row, bool strict, List<string> trace)
    {
        var id = Number(row["user_id"], !strict && row["user_id"] == null ? 0 : -1);
        if (id < 0) throw new BusinessError("BAD_USER", "Некорректный user_id");
        var old = id == 0 ? new JsonObject() : Find(users, id, "USER");
        var user = strict ? new JsonObject() : old.DeepClone().AsObject();
        foreach (var pair in row) user[pair.Key] = pair.Value?.DeepClone();
        if (strict)
        {
            foreach (var k in new[] { "user_first_name", "user_last_name", "user_first_name_lat", "user_last_name_lat" })
                if (Text(user[k]) == "") throw new BusinessError("BAD_USER", "Не заполнено " + k);
            if (Number(user["user_company_id"]) <= 0 || Number(user["user_country_id"]) <= 0 ||
                Text(user["user_sex"]) is not ("M" or "F") ||
                !DateOnly.TryParseExact(Text(user["user_birthdate"]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new BusinessError("BAD_USER", "Проверьте компанию, страну, пол и дату рождения");
        }
        if (!user.Any(x => x.Key != "user_id" && x.Value != null)) throw new BusinessError("BAD_USER", "Пустой профиль");
        foreach (var key in new[] { "user_login", "user_tab_num", "user_guid" })
        {
            var value = Text(user[key]);
            if (value != "" && users.Any(x => x.Key != id && Number(x.Value["user_company_id"]) == Number(user["user_company_id"]) &&
                value.Equals(Text(x.Value[key]), StringComparison.OrdinalIgnoreCase)))
                throw new BusinessError("DUPLICATE_USER", "Дубликат " + key + " в компании");
        }
        if (id == 0) id = ++sequence;
        user["user_id"] = id;
        users[id] = user;
        trace.Add($"Записан сотрудник #{id}");
        return Field("user", user);
    }

    JsonObject Dispatch(string method, JsonObject p, JsonObject data, List<string> trace)
    {
        int uid = Number(p["userId"]), gid = Number(p["groupId"]), oid = Number(p["orderId"]);
        JsonObject User() => Find(users, uid, "USER");
        JsonObject Order() => Find(orders, oid, "ORDER");
        JsonArray Seed(string key) => data[key] as JsonArray ?? new();
        IEnumerable<JsonObject> All(string key, Dictionary<int, JsonObject> table) => Seed(key).OfType<JsonObject>().Concat(table.Values);
        var search = Text(p["search"]);
        var company = Number(p["companyId"]);
        if (data["responses"] is JsonObject overrides && overrides[method] is JsonObject fixture)
        {
            trace.Add("Тестовые данные responses." + method);
            return fixture.DeepClone().AsObject();
        }
        switch (method)
        {
            case "setUser": return SaveUser(Required(p["user"], "user"), data["strictUsers"]?.ToString() == "true", trace);
            case "getUser": return Field("user", User());
            case "getUsers":
                var ids = (p["users"] is JsonObject o ? o["int"] : p["users"]) as JsonArray ??
                    throw new BusinessError("BAD_PARAMS", "Нужен массив users.int");
                return Field("users", Rows(ids.Select(x => Find(users, Number(x), "USER"))));
            case "getUsersByTabNum":
                if (Text(p["tabNum"]) == "") throw new BusinessError("BAD_PARAMS", "Нужен tabNum");
                return Field("users", Rows(users.Values.Where(x => Text(x["user_tab_num"]) == Text(p["tabNum"]))));
            case "getUserList":
                var limit = Math.Clamp(Number(p["limit"], 100), 1, 10000);
                var page = Math.Clamp(Number(p["page"], 1), 1, 200000);
                return Field("users", Rows(users.Values.Where(x => (company == 0 || Number(x["user_company_id"]) == company) &&
                    (Number(p["withDeleted"]) == 1 || Number(x["user_mark_to_delete"]) == 0) &&
                    new[] { "user_first_name", "user_last_name", "user_login", "user_email", "user_tab_num" }.Any(k =>
                        Text(x[k]).Contains(search, StringComparison.OrdinalIgnoreCase))).Skip((page - 1) * limit).Take(limit)));
            case "sendSetPasswordEmail":
                User(); trace.Add("Отправка письма имитирована"); return new();
            case "cloneUser":
                var clone = Find(users, Number(p["parentId"]), "USER").DeepClone().AsObject();
                clone["user_id"] = 0; clone["user_company_id"] = company;
                var created = SaveUser(clone, false, trace);
                return new() { ["success"] = true, ["user_id"] = created["user"]!["user_id"]!.DeepClone() };
            case "attachUser":
                var parent = Find(users, Number(p["parentId"]), "USER");
                User()["user_parent_id"] = parent["user_id"]!.DeepClone();
                return new() { ["success"] = true, ["user_id"] = uid };
            case "getCountryList":
                return Field("countries", data["countries"] as JsonArray ?? new JsonArray(new JsonObject
                {
                    ["country_id"] = 1,
                    ["country_code"] = "RU",
                    ["country_code_iso3"] = "RUS",
                    ["country_name"] = "Россия"
                }));
            case "getAirlineList": return Field("airlines", Seed("airlines"));
            case "getTravelPolicyList": return Field("travelPolicy", Seed("travelPolicy"));
            case "setGroup":
                var group = Required(p["group"], "group");
                if (Text(group["employee_group_name"]) == "") throw new BusinessError("BAD_GROUP", "Нет названия отдела");
                return Field("groups", Rows([Put(groups, group, "employee_group_id", "GROUP", Seed("groups").Select(x => Number(x?["employee_group_id"])).DefaultIfEmpty().Max())]));
            case "groupsList":
                return Field("groups", Rows(All("groups", groups).Where(x =>
                    Text(x["employee_group_name"]).Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    (p["companyId"] is JsonArray a ? a.Count == 0 || a.Any(i => Number(i) == Number(x["employee_group_company_id"])) :
                        company == 0 || company == Number(x["employee_group_company_id"])))));
            case "addUserToGroup":
                var dept = All("groups", groups).FirstOrDefault(x => Number(x["employee_group_id"]) == gid)
                    ?? throw new BusinessError("GROUP_NOT_FOUND", "Нет отдела");
                User()["user_employee_group"] = gid;
                return Field("group", dept);
            case "detachUser": User()["user_employee_group"] = 0; return new();
            case "setDocument":
                User();
                var doc = ConvertFields(p);
                doc.Remove("user_id"); doc["document_user_id"] = uid;
                if (Number(doc["document_id"]) != 0 && Number(Find(documents, Number(doc["document_id"]), "DOCUMENT")["document_user_id"]) != uid)
                    throw new BusinessError("DOCUMENT_NOT_FOUND", "Нет документа сотрудника");
                return Field("document", Put(documents, doc, "document_id", "DOCUMENT"));
            case "getDocumentList":
                User(); return Field("documents", Rows(documents.Values.Where(x => Number(x["document_user_id"]) == uid)));
            case "setCard":
                User();
                if (Number(p["delete"]) == 1) cards.Remove(Number(p["cardId"]));
                else Put(cards, ConvertFields(p), "card_id", "CARD");
                return new();
            case "setCompanyAnalytic": return Field("analytic", Put(analytics, ConvertFields(p), "analytic_id", "ANALYTIC"));
            case "getCompanyAnalyticsList": return Field("analytics", Rows(All("analytics", analytics)));
            case "setAnalyticMass":
                User(); assignments[uid] = Required(p["analytics"], "analytics").DeepClone().AsObject();
                return Field("analytic", assignments[uid]["useranalytic"]);
            case "setApprovalScheme":
                var list = Required(p["approvalScheme"], "approvalScheme")["approvalSchemes"] as JsonArray ??
                    throw new BusinessError("BAD_PARAMS", "Нужен approvalSchemes");
                return Field("approvalSchemes", Rows(list.Select(x => Put(schemes, Required(x, "scheme"), "approval_scheme_id", "SCHEME"))));
            case "getApprovalSchemesList": return Field("approvalSchemesList", Rows(All("approvalSchemesList", schemes)));
            case "setOrderWithCityRestrictions":
                var row = ConvertFields(Required(p["orderData"], "orderData"));
                row["order_id"] = oid;
                var saved = Put(orders, row, "order_id", "ORDER");
                trace.Add("Записана поездка #" + saved["order_id"]);
                return Field("order", saved);
            case "getOrder": return Field("orderDetailed", new JsonObject { ["order"] = Order().DeepClone(), ["order_passengers"] = People(oid) });
            case "getOrders": return Field("orders", Rows(All("orders", orders)));
            case "closeOrder": Order()["order_is_closed"] = true; return Field("order", Order());
            case "setOrderPassengers":
                Order(); User();
                if (!passengers.ContainsKey(oid)) passengers[oid] = new();
                if (Number(p["delete"]) == 1) passengers[oid].Remove(uid); else passengers[oid].Add(uid);
                return Field("passengers", People(oid));
            case "setOrderApprove":
                if (Number(p["approve"]) is not (2 or 3)) throw new BusinessError("BAD_PARAMS", "Ожидается 2 или 3");
                Order()["order_approve_status"] = Number(p["approve"]); return new();
            case "getOrderApprovalStatus": return Field("order_approve_status", Number(Order()["order_approve_status"]));
            case "isPreApprovalNeeded": return Field("isPreApprovalNeeded", data["isPreApprovalNeeded"] ?? false);
            case "getOrdersApprovalInfo":
                return Field("orders", Rows(orders.Where(x => Number(x.Value["order_approve_status"]) == 2)
                .Select(x => new JsonObject { ["orderId"] = x.Key })));
            case "printServiceZip":
            case "printOrderZip":
                using (var stream = new MemoryStream())
                {
                    using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true))
                    using (var writer = new StreamWriter(archive.CreateEntry("mock.txt").Open()))
                        writer.Write("MockLab test ticket");
                    return new() { ["data"] = Convert.ToBase64String(stream.ToArray()), ["extension"] = "zip" };
                }
            default: throw new BusinessError("UNKNOWN_METHOD", "Неизвестный метод");
        }
    }

    JsonArray People(int oid) => Rows((passengers.GetValueOrDefault(oid) ?? []).Select(id => new JsonObject
    {
        ["order_passenger_order_id"] = oid,
        ["order_passenger_passenger_id"] = id,
        ["order_passenger_is_active"] = 1
    }));
}
