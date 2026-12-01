# ApiServiceExtensions Explained

> **Source File:** [ApiServiceExtensions.cs](file:///F:/Mazen/Projects/Brouj/src/Brouj.API/Extensions/ApiServiceExtensions.cs)

---

## 1. What This File Is
`ApiServiceExtensions.cs` is the central dependency injection (DI) configuration module for the Brouj Web API transport layer. It validates critical deployment parameters at startup, hardens the ASP.NET Core web server (Kestrel, forwarded headers, HTTPS redirection, CORS, and rate limiting), configures MVC controller pipeline options (error sanitization, upload bounding), and registers API-specific MediatR pipeline behaviors.

---

## 2. In-Depth Answers to Specific Questions

### Question 1: What is `services.AddSingleton(Options.Create(api))` and `services.AddSingleton(Options.Create(rates))`? Why were they added, and what happens if removed?

```csharp
// Freeze the validated snapshot so a configuration reload cannot bypass startup validation.
services.AddSingleton(Options.Create(api));
services.AddSingleton(Options.Create(rates));
```

#### What it does:
In ASP.NET Core, the Options pattern (`Microsoft.Extensions.Options`) provides strongly-typed configuration settings.
`Options.Create<T>(instance)` wraps an existing in-memory object instance inside an `OptionsWrapper<T>`, which implements `IOptions<T>`. Registering it with `services.AddSingleton(...)` makes this specific pre-built wrapper available to any service requesting `IOptions<ApiOptions>` or `IOptions<RateLimitOptions>` via constructor dependency injection.

#### Why it was added:
1. **Startup Validation Gate**: The configuration sections are retrieved and immediately validated via `Validate(api, rates)` at startup. If any setting is invalid (e.g., non-HTTPS baseUrl, non-positive limits, invalid proxy IPs), an exception is thrown before the server binds any network socket.
2. **Immutability and Reload-Proof Security**: If the conventional `services.Configure<ApiOptions>(configuration.GetSection("Api"))` were used, ASP.NET Core would support dynamic configuration reloading (`IOptionsSnapshot<T>` / `IOptionsMonitor<T>`). If someone modified `appsettings.json` or an environment variable while the app was running, unvalidated settings (e.g. allowing HTTP origins, disabling limits, or spoofing proxy IPs) could bypass the startup validation logic. Wrapping the validated snapshot in `Options.Create(...)` freezes the validated object for the entire lifecycle of the application.
3. **Supplying Required DI Dependencies**: Both `RequestLimitsMiddleware` and the host-header validation middleware in `Program.cs` inject `IOptions<ApiOptions>`.

#### What happens if removed:
- **Application Crash**: When a request hits `Program.cs` (line 52: `context.RequestServices.GetRequiredService<IOptions<ApiOptions>>()`) or reaches `RequestLimitsMiddleware`, the DI container will fail with:
  ```text
  InvalidOperationException: Unable to resolve service for type 'Microsoft.Extensions.Options.IOptions<Brouj.API.Configuration.ApiOptions>' while attempting to activate 'Brouj.API.Middleware.RequestLimitsMiddleware'.
  ```
  The application will fail on its first incoming HTTP request.

---

### Question 2: Why is only `ConcurrencyExceptionBehavior` registered here when other pipeline behaviors exist?

```csharp
// Registered after Application behaviors so concurrency is sanitized before its provider-error catch.
services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ConcurrencyExceptionBehavior<,>));
```

#### Where the other pipeline behaviors are:
All other MediatR behaviors belong to the **Application core** (`src/Brouj.Application/Behaviors`) and are registered in `Brouj.Application/DependencyInjection.cs`:
- `LoggingBehavior<,>`
- `FeatureFailureBehavior<,>`
- `AuthorizationBehavior<,>`
- `ValidationBehavior<,>`
- `CommittedEffectsBehavior<,>`
- `TransactionBehavior<,>`

They are registered inside `builder.Services.AddApplication()`.

#### Why `ConcurrencyExceptionBehavior` is registered in `ApiServiceExtensions`:
1. **Clean Architecture Separation**: `ConcurrencyExceptionBehavior` resides in `src/Brouj.API/Extensions/ConcurrencyExceptionBehavior.cs`. Its sole job is to catch EF Core's `DbUpdateConcurrencyException` and translate it into `ApiConcurrencyException` (defined in `Brouj.API.Middleware`). `ApiConcurrencyException` is an HTTP transport concern mapped directly to **HTTP 409 Conflict** by `ExceptionHandlingMiddleware`. The `Application` layer has no knowledge of HTTP status codes or API-level exceptions.
2. **MediatR Pipeline Registration Order**:
   In MediatR, open behaviors execute in the order they are registered in the `IServiceCollection`.
   Because `builder.Services.AddApplication()` is called first in `Program.cs`, followed by `builder.Services.AddApiServices()`, the pipeline order wraps as:
   ```text
   LoggingBehavior
     └── FeatureFailureBehavior
           └── AuthorizationBehavior
                 └── ValidationBehavior
                       └── CommittedEffectsBehavior
                             └── TransactionBehavior
                                   └── ConcurrencyExceptionBehavior
                                         └── Handler (e.g., Command/Query)
   ```
   Notice that `FeatureFailureBehavior` has a generic `catch (Exception ex) when (ex is DbUpdateException or DbException)` that catches database exceptions and throws `FeaturePersistenceException` (which maps to a generic HTTP 500). Because `ConcurrencyExceptionBehavior` is registered **after** Application behaviors, it executes **closer to the handler** (inside `FeatureFailureBehavior`).
   When `DbContext.SaveChangesAsync()` throws a `DbUpdateConcurrencyException`, `ConcurrencyExceptionBehavior` intercepts it first and throws `ApiConcurrencyException`, allowing the API middleware to return a client-friendly `409 Conflict` instead of an erroneous `500 Internal Server Error`.

---

### Question 3: What is `services.AddControllers` and why does it add `UploadValidationFilter`?

```csharp
services.AddControllers(options => options.Filters.Add<UploadValidationFilter>())
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.MaxDepth = api.MaximumJsonDepth;
        options.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        options.JsonSerializerOptions.Converters.Add(new EgyptDateTimeOffsetJsonConverter());
    });
```

#### What `services.AddControllers` is:
`AddControllers()` registers the core ASP.NET Core MVC services needed for Web API controllers (model binding, validation, action routing, formatters, and filters). Unlike `AddControllersWithViews()` or `AddMvc()`, it excludes Razor views, Tag Helpers, and HTML page rendering engines, minimizing overhead for a headless RESTful API.

#### Why `UploadValidationFilter` is registered globally:
1. **Targeted Automatic Enforcement**:
   Instead of requiring developers to manually decorate each upload action with an attribute, `UploadValidationFilter` checks the endpoint metadata:
   ```csharp
   var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
   if (policy != RateLimitCategories.FileUploads)
   {
       await next();
       return;
   }
   ```
   Any endpoint tagged with the `FileUploads` rate-limiting policy is automatically protected.
2. **Pre-execution Upload Bounds**:
   Before controller actions invoke business logic or downstream storage writers:
   - It validates that exactly one non-empty file is uploaded (`files.Count != 1 || files[0].Length == 0 => 400 Bad Request`).
   - It verifies that individual file sizes do not exceed `Math.Min(_options.MaxFileSizeBytes, 5MB)` (`status = 413 Payload Too Large`).
3. **Immediate Short-Circuiting**:
   If validation fails, it generates a sanitized `SafeProblems.Create(context.HttpContext, status)` response immediately, preventing memory buffering and wasted storage/CPU processing.
4. **Zero Overhead for Other Routes**:
   For regular JSON/read endpoints, `policy != FileUploads` short-circuits instantly to `await next()`.

---

### Question 4: What is `services.Configure<ApiBehaviorOptions>`, what is `ApiBehaviorOptions`, and what does the code inside it do?

```csharp
services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var oversized = context.ModelState.Values.SelectMany(value => value.Errors)
            .Any(error => error.Exception is BadHttpRequestException { StatusCode: 413 });
        var status = oversized ? 413 : 400;
        var result = new ObjectResult(SafeProblems.Create(context.HttpContext, status)) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");

        return result;
    };
});
```

#### What `ApiBehaviorOptions` is:
When controllers use the `[ApiController]` attribute, ASP.NET Core enables opinionated API behaviors, including:
- Automatic 400 responses when `ModelState.IsValid == false`.
- Parameter source inference (`[FromBody]`, `[FromQuery]`).
- Multipart/form-data request inference.

`ApiBehaviorOptions` configures these behaviors, specifically `InvalidModelStateResponseFactory`, which controls the response created when model binding or model validation fails.

#### What the custom code inside it does:
1. **Detecting 413 Payload Too Large vs 400 Bad Request**:
   When ASP.NET Core deserializes JSON bodies or form parameters, if the request exceeds limits, Kestrel or the model binder generates a `BadHttpRequestException` with status code 413 and puts it into `ModelState`. By default, ASP.NET Core would mask this as a generic 400 Bad Request. This lambda scans `context.ModelState.Values` for any error containing a `BadHttpRequestException { StatusCode: 413 }`. If found, it responds with **413 Payload Too Large**; otherwise, it returns **400 Bad Request**.
2. **Information Leakage Prevention**:
   The default factory outputs `ValidationProblemDetails`, which dumps detailed internal exception messages, CLR property names, and parser stack details. In production, this leaks implementation details. Using `SafeProblems.Create(context.HttpContext, status)` ensures a sanitized RFC 7807 response containing only a standard message and a `traceId`.
3. **Standard RFC 7807 Header**:
   `result.ContentTypes.Add("application/problem+json")` guarantees compliance with HTTP problem standards.

---

### Question 5: What is `services.Configure<FormOptions>`?

```csharp
services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = api.MultipartBodyLimitBytes);
```

#### What it is:
`FormOptions` (from `Microsoft.AspNetCore.Http.Features`) configures how ASP.NET Core's form parser processes HTML form submissions and `multipart/form-data` uploads.

#### What it configures:
- `MultipartBodyLengthLimit`: Sets the maximum allowable cumulative size in bytes for the **entire multipart request body**.
- Default value in ASP.NET Core: **128 MB** (134,217,728 bytes).
- Why configure it here:
  Allowing 128 MB multipart bodies exposes the API to memory exhaustion and Denial-of-Service (DoS) attacks. Configuring this to `api.MultipartBodyLimitBytes` sets a strict upper ceiling on file uploads at the form-reader layer.

---

### Question 6: What is `services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>`?

```csharp
services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = Math.Max(api.JsonBodyLimitBytes, api.MultipartBodyLimitBytes);
});
```

#### What it is:
`KestrelServerOptions` configures Kestrel, the low-level, high-performance web server built into ASP.NET Core that listens on network sockets.

#### What each line does:
1. `options.AddServerHeader = false;`:
   - By default, Kestrel includes the response header `Server: Kestrel`.
   - Removing this prevents fingerprinting of the web server by attackers and automated scanners searching for known Kestrel vulnerabilities.
2. `options.Limits.MaxRequestBodySize = Math.Max(api.JsonBodyLimitBytes, api.MultipartBodyLimitBytes);`:
   - Configures the socket/transport-level maximum incoming request body size (Kestrel default is ~28.6 MB).
   - Any request exceeding this limit is terminated immediately at the TCP/transport layer before Kestrel buffers the stream into application memory.
   - Using `Math.Max(...)` ensures that legitimate large multipart uploads are accepted, while any payload exceeding the maximum allowed size is blocked at the lowest possible network level.

---

### Question 7: What is `services.AddHttpsRedirection`?

```csharp
services.AddHttpsRedirection(options => options.HttpsPort = new Uri(api.BaseUrl).Port);
```

#### What it is:
`AddHttpsRedirection` configures the options (`HttpsRedirectionOptions`) for ASP.NET Core's HTTPS redirection middleware (`app.UseHttpsRedirection()`). When an unencrypted HTTP request hits the server, the middleware responds with an HTTP 307 or 308 redirect to the HTTPS equivalent.

#### Why `HttpsPort` is explicitly configured:
- If `HttpsPort` is omitted, ASP.NET Core attempts to discover the port from `ASPNETCORE_HTTPS_PORT`, the server listening addresses, or defaults to 443. In reverse proxy, containerized, or development environments where the HTTPS port is custom (e.g., 7001, 5001, 8443), redirection can fail or redirect to the wrong port.
- By extracting the port directly from `api.BaseUrl` (`new Uri(api.BaseUrl).Port`), every HTTP request is guaranteed to redirect to the exact configured HTTPS port.

---

### Question 8: What is `services.Configure<ForwardedHeadersOptions>`?

```csharp
services.Configure<ForwardedHeadersOptions>(options =>
{
    // Empty trust lists plus enabled forwarding mean trust-all in ASP.NET Core. Disable instead.
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    options.ForwardedHeaders = api.TrustedProxies.Length == 0 ? ForwardedHeaders.None
        : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = api.ForwardLimit;

    foreach (var address in api.TrustedProxies)
    {
        options.KnownProxies.Add(IPAddress.Parse(address));
    }
});
```

#### What it is:
When an API runs behind reverse proxies or load balancers (e.g. NGINX, Cloudflare, Traefik, AWS ALB), the external connection terminates at the proxy. Kestrel sees the proxy's IP address and the internal protocol (usually HTTP).
Proxies send headers such as `X-Forwarded-For` (real client IP) and `X-Forwarded-Proto` (original scheme, `https`).
`ForwardedHeadersOptions` configures `app.UseForwardedHeaders()`, which rewrites `context.Connection.RemoteIpAddress` and `context.Request.Scheme` based on these headers.

#### Why it is configured with strict security in Brouj:
1. **Preventing IP Spoofing**:
   In ASP.NET Core, if forwarded headers are enabled without configuring `KnownProxies`, or if misconfigured, an untrusted client can send a forged `X-Forwarded-For: 1.2.3.4` header, and the server would trust it.
   The code explicitly:
   - Clears default loopback networks (`KnownProxies.Clear()` and `KnownIPNetworks.Clear()`).
   - If `TrustedProxies` is empty, disables forwarding entirely (`ForwardedHeaders.None`).
   - Only processes forwarded headers if the immediate TCP connection originates from an IP address explicitly listed in `api.TrustedProxies`.
2. **`ForwardLimit`**:
   Sets how many hops back to inspect. This prevents malicious clients from appending fake IP addresses to the end of the `X-Forwarded-For` chain.
3. **Crucial for Rate Limiting**:
   In `ApiServiceExtensions.cs` (lines 120-121):
   ```csharp
   context.Connection.RemoteIpAddress?.ToString() ?? "unknown"
   ```
   is used as the key for the fixed-window rate limiter partitions! If forwarded headers were not verified against trusted proxies, an attacker could rotate arbitrary `X-Forwarded-For` headers to bypass all rate limits.

---

## 3. Defense-in-Depth Request Lifecycle Flow

```mermaid
flowchart TD
    Client["Client HTTP/HTTPS Request"] --> Kestrel["1. Kestrel Server Level\n• AddServerHeader = false\n• MaxRequestBodySize cap"]
    Kestrel --> Forwarded["2. ForwardedHeaders Middleware\n• Verify proxy in TrustedProxies\n• Resolve real RemoteIpAddress & Scheme"]
    Forwarded --> HostCheck["3. Host Header Validation\n• Matches api.BaseUrl host exactly"]
    HostCheck --> HttpsRedir["4. HttpsRedirection\n• Redirects HTTP to api.BaseUrl HTTPS Port"]
    HttpsRedir --> RateLimiter["5. RateLimiter Middleware\n• Partitioned by verified RemoteIpAddress"]
    RateLimiter --> ReqLimits["6. RequestLimitsMiddleware\n• Enforces JsonBodyLimitBytes"]
    ReqLimits --> FormOpts["7. FormOptions\n• Enforces MultipartBodyLengthLimit"]
    FormOpts --> ApiBehavior["8. ApiBehaviorOptions\n• Maps payload size errors to 413\n• Sanitizes model validation to SafeProblems"]
    ApiBehavior --> UploadFilter["9. UploadValidationFilter (Global Action Filter)\n• Restricts file count and 5MB single file limit"]
    UploadFilter --> MediatR["10. MediatR Pipeline Execution"]
    
    subgraph MediatRPipeline ["MediatR Pipeline Order"]
        Logging["LoggingBehavior"] --> FeatureFail["FeatureFailureBehavior"]
        FeatureFail --> Auth["AuthorizationBehavior"]
        Auth --> Validation["ValidationBehavior"]
        Validation --> Committed["CommittedEffectsBehavior"]
        Committed --> Tx["TransactionBehavior"]
        Tx --> Concurrency["ConcurrencyExceptionBehavior (Catches DbUpdateConcurrencyException -> ApiConcurrencyException)"]
        Concurrency --> Handler["Handler (DbContext.SaveChangesAsync)"]
    end
    
    MediatR --> MediatRPipeline
    Concurrency -.->|"ApiConcurrencyException (409 Conflict)"| ExceptionHandler["ExceptionHandlingMiddleware"]
```

---

## 4. Role in the Project
`ApiServiceExtensions.cs` serves as the **outer defense perimeter** of the Brouj backend. It connects the ASP.NET Core web host directly to the application's configuration models and ensures that every request passing through controllers into the MediatR pipeline has been validated, sized, throttled, authenticated, and sanitized.

---

## 5. What Would Happen Without It
- **Crash on Startup/First Request**: Without `Options.Create(api)`, middlewares resolving `IOptions<ApiOptions>` will fail immediately.
- **Resource Exhaustion (DoS)**: Without Kestrel and FormOptions limits, 100MB+ payloads would be buffered into server RAM.
- **Rate Limit Bypass & IP Spoofing**: Without `ForwardedHeadersOptions` proxy restrictions, clients could spoof `X-Forwarded-For` headers and bypass rate limits.
- **500 Errors on Conflicts**: Without `ConcurrencyExceptionBehavior`, optimistic concurrency conflicts during simultaneous entity edits would be sanitized as 500 Internal Server Errors instead of returning HTTP 409 Conflict.
- **Information Disclosure**: Without `ApiBehaviorOptions` and `SafeProblems`, raw internal exceptions and model binding errors would be returned directly to public clients.
