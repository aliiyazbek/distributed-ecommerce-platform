FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY publish-api/ .
ENTRYPOINT ["dotnet", "Host.dll"]
