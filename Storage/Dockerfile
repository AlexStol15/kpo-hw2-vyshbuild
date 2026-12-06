FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Storage/Storage.csproj Storage/
RUN dotnet restore Storage/Storage.csproj
COPY Storage/ Storage/
RUN dotnet publish Storage/Storage.csproj -c Release --no-restore -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Storage.dll"]

