FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY UrlShortener.slnx ./
COPY src/UrlShortener.Core/*.csproj src/UrlShortener.Core/
COPY src/UrlShortener.Infrastructure/*.csproj src/UrlShortener.Infrastructure/
COPY src/UrlShortener.Web/*.csproj src/UrlShortener.Web/
RUN dotnet restore src/UrlShortener.Web
COPY src/ src/
RUN dotnet publish src/UrlShortener.Web -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "UrlShortener.Web.dll"]
