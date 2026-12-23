FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY . .
RUN dotnet restore src/Magntre.Ledger.Server --locked-mode
RUN dotnet publish src/Magntre.Ledger.Server --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled@sha256:a6fc620aae47a926d932f1e076c5f0e97028e39ae3619ddffb8bdc7570b163d4
WORKDIR /app
COPY --from=build /app /src/LICENSE ./
USER 1654
ENTRYPOINT ["dotnet", "/app/Magntre.Ledger.Server.dll"]
CMD ["serve"]
