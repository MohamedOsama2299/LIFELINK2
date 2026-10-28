$ErrorActionPreference = "Stop"
$BaseUrl = "http://localhost:5156"
$timestamp = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$randomSuffix = Get-Random -Minimum 100 -Maximum 999

$adminEmail = "admin_${timestamp}_${randomSuffix}@lifelink-test.com"
$donorEmail = "donor_${timestamp}_${randomSuffix}@lifelink-test.com"
$password   = "TestSecureP@ss123!"

$adminNationalId = "1" + [string]$timestamp + [string]$randomSuffix
$donorNationalId = "2" + [string]$timestamp + [string]$randomSuffix

# Register Admin
$adminRegisterPayload = @{
    fullName    = "Hospital Admin"
    email       = $adminEmail
    password    = $password
    bloodType   = "O+"
    phoneNumber = "01011112222"
    gender      = 1
    nationalId  = $adminNationalId
    dateOfBirth = "1990-01-01T00:00:00Z"
    role        = "Admin"
    latitude    = 30.0444
    longitude   = 31.2357
} | ConvertTo-Json
$adminRegRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -ContentType "application/json" -Body $adminRegisterPayload
$adminToken = $adminRegRes.token
$adminId = $adminRegRes.userId

# Register Donor
$donorRegisterPayload = @{
    fullName    = "Tracking Donor"
    email       = $donorEmail
    password    = $password
    bloodType   = "A+"
    phoneNumber = "01133334444"
    gender      = 1
    nationalId  = $donorNationalId
    dateOfBirth = "1995-05-15T00:00:00Z"
    role        = "Donor"
    latitude    = 30.0444
    longitude   = 31.2357
} | ConvertTo-Json
$donorRegRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -ContentType "application/json" -Body $donorRegisterPayload
$donorToken = $donorRegRes.token
$donorId = $donorRegRes.userId

# Create Request
$requestPayload = @{
    userId            = $adminId
    patientName       = "Live Tracking Patient"
    bloodTypeRequired = "A+"
    urgencyLevel      = "Urgent"
    latitude          = 30.0460
    longitude         = 31.2370
    expiresAt         = (Get-Date).AddDays(2).ToString("o")
    isExchange        = $false
} | ConvertTo-Json
$createReqRes = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests" -Method Post -ContentType "application/json" -Headers @{ Authorization = "Bearer $adminToken" } -Body $requestPayload
$requestId = $createReqRes.id

# Donor Accepts Request
$acceptPayload = @{
    isAccepted = $true
    notes      = "On my way via Ring Road"
} | ConvertTo-Json
$acceptRes = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/$requestId/respond" -Method Post -ContentType "application/json" -Headers @{ Authorization = "Bearer $donorToken" } -Body $acceptPayload

# Donor sends GPS location update
$locPayload = @{
    latitude  = 30.012345
    longitude = 31.234567
} | ConvertTo-Json
$locRes = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/requests/$requestId/location" -Method Post -ContentType "application/json" -Headers @{ Authorization = "Bearer $donorToken" } -Body $locPayload

Write-Host "Live Location HTTP Status Result:"
$locRes | ConvertTo-Json
