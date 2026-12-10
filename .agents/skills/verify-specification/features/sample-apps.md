# Sample Apps (App1 and App2)

Sample App1 and Sample App2 are the web API samples demonstrating built-in `RepositoryBase<T>`, separate `IReadRepositoryBase<T>`, direct `DbContext` `WithSpecification`, and explicit `Select(...)` DTO and primitive projections without AutoMapper (since #220). Each app seeds `Customer1` and `Customer2` (with two addresses each) when it starts.

## Sub-features

- `app1-endpoints`: `GET /customers`, `GET /customers/{id}` (`200` / `404`), `POST /customers`, and `PUT /customers/{id}` returning `CustomerDto` JSON using explicit `Select(...)` projections and entity mapping.
- `app2-endpoints`: `GET /customers`, `GET /customers/{id}` (`200` / `404`), `GET /customers/v2/{id}`, `GET /customers/v3/{id}`, and `GET /customer-names/{id}` returning DTO and primitive results without AutoMapper.

## How to get to it (user POV)

- Run `samples/OpenSpecification.Sample.App1` or `samples/OpenSpecification.Sample.App2` and call their `/customers` endpoints or Swagger UI at `/swagger`.

## Driving it with verify

Preconditions:

- `verify doctor` passes.
- `T` is a tree from `verify tree <commit>`.

- **Sample App1.** Run App1 on a loopback port against `VerifySpecificationSampleApp1` on `spec-sql` under the shared lock:

  ```bash
  SQL=${SPECIFICATION_TEST_SQL_SERVER:-'Server=localhost,1433;User Id=sa;Password=P@ssW0rd!;TrustServerCertificate=True'}
  ConnectionStrings__DbConnection="$SQL;Database=VerifySpecificationSampleApp1" \
  flock --close ~/.cache/specification-spec-sql.lock bash -c '
    dotnet run --project "$0/samples/OpenSpecification.Sample.App1" --no-launch-profile --urls http://127.0.0.1:5292 > "$0/app1.log" 2>&1 &
    app=$!
    for i in $(seq 120); do curl -sf -o /dev/null http://127.0.0.1:5292/customers && break; sleep 1; done
    curl -sf "http://127.0.0.1:5292/customers"; echo
    curl -s -w " HTTP:%{http_code}\n" "http://127.0.0.1:5292/customers/1"
    curl -s -o /dev/null -w "unknown:%{http_code}\n" "http://127.0.0.1:5292/customers/999"
    created=$(curl -sf -X POST -H "Content-Type: application/json" -d "{\"name\":\"Customer3\",\"age\":40,\"addresses\":[{\"street\":\"Street3_1\"}]}" "http://127.0.0.1:5292/customers")
    echo "post:$created"
    id=$(printf "%s" "$created" | jq -r ".id")
    curl -sf -X PUT -H "Content-Type: application/json" -d "{\"name\":\"Customer3Updated\",\"age\":41}" "http://127.0.0.1:5292/customers/$id"; echo
    kill "$app"; wait "$app"
  ' "$T"
  ```

  `GET /customers` returns both `Customer1` and `Customer2` with their addresses; `GET /customers/1` returns `Customer1` (`HTTP:200`); `GET /customers/999` returns `unknown:404`; `POST /customers` returns the created `Customer3` DTO with its address; and `PUT /customers/<id>` returns `Customer3Updated` (`age: 41`).

- **Sample App2.** Run App2 on a loopback port against `VerifySpecificationSampleApp2` on `spec-sql` under the shared lock:

  ```bash
  SQL=${SPECIFICATION_TEST_SQL_SERVER:-'Server=localhost,1433;User Id=sa;Password=P@ssW0rd!;TrustServerCertificate=True'}
  ConnectionStrings__DbConnection="$SQL;Database=VerifySpecificationSampleApp2" \
  flock --close ~/.cache/specification-spec-sql.lock bash -c '
    dotnet run --project "$0/samples/OpenSpecification.Sample.App2" --no-launch-profile --urls http://127.0.0.1:5293 > "$0/app2.log" 2>&1 &
    app=$!
    for i in $(seq 120); do curl -sf -o /dev/null http://127.0.0.1:5293/customers && break; sleep 1; done
    curl -sf "http://127.0.0.1:5293/customers"; echo
    curl -s -w " HTTP:%{http_code}\n" "http://127.0.0.1:5293/customers/1"
    curl -s -o /dev/null -w "unknown:%{http_code}\n" "http://127.0.0.1:5293/customers/999"
    curl -sf "http://127.0.0.1:5293/customers/v2/1"; echo
    curl -sf "http://127.0.0.1:5293/customers/v3/1"; echo
    curl -sf "http://127.0.0.1:5293/customer-names/1"; echo
    kill "$app"; wait "$app"
  ' "$T"
  ```

  `GET /customers` returns both seeded customers with addresses; `GET /customers/1`, `/customers/v2/1`, and `/customers/v3/1` each return `Customer1` with its two addresses; `GET /customers/999` returns `unknown:404`; and `GET /customer-names/1` returns `"Customer1"`.

## Gotchas

- Each sample app drops and recreates the database named in `ConnectionStrings__DbConnection` on startup; always point it at a dedicated `VerifySpecificationSampleApp{1,2}` database under the shared `spec-sql` lock.
- `--no-launch-profile` avoids HTTPS redirection and `launchSettings.json` port conflicts on loopback HTTP.
