FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/GrocerySaaS.Storefront/GrocerySaaS.Storefront.csproj
RUN dotnet publish src/GrocerySaaS.Storefront/GrocerySaaS.Storefront.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
RUN mkdir -p /app/wwwroot/uploads /app/tenant-logos /var/lib/grocery-saas/customer-keys && chown -R $APP_UID:$APP_UID /app/wwwroot/uploads /app/tenant-logos /var/lib/grocery-saas
USER $APP_UID
ENTRYPOINT ["dotnet", "GrocerySaaS.Storefront.dll"]
