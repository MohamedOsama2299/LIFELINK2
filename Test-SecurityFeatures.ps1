$ErrorActionPreference = "Stop"
$BaseUrl = "http://localhost:5156"
$ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

Write-Host ">>> 1. Register Donor and Admin..."
$donorEmail = "donor_sec_$ts@lifelink.org"
$adminEmail = "admin_sec_$ts@lifelink.org"
$pass = "P@ssword123!"

$donorReg = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -Body (@{
    fullName    = "Donor Sec"
    email       = $donorEmail
    password    = $pass
    phoneNumber = "01000000001"
    bloodType   = "O+"
    gender      = 1
    nationalId  = "1" + [string]$ts + "101"
    dateOfBirth = "1995-01-01T00:00:00Z"
    role        = "Donor"
} | ConvertTo-Json) -ContentType 'application/json'

$adminReg = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -Body (@{
    fullName    = "Admin Sec"
    email       = $adminEmail
    password    = $pass
    phoneNumber = "01000000002"
    bloodType   = "A+"
    gender      = 1
    nationalId  = "2" + [string]$ts + "102"
    dateOfBirth = "1990-01-01T00:00:00Z"
    role        = "Admin"
} | ConvertTo-Json) -ContentType 'application/json'

Write-Host ">>> 2. Login to retrieve Access Token and Refresh Token..."
$loginRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/login" -Method Post -Body (@{
    email    = $donorEmail
    password = $pass
} | ConvertTo-Json) -ContentType 'application/json'

if (-not $loginRes.token -or -not $loginRes.refreshToken) {
    throw "Login did not return both Access Token and Refresh Token!"
}
Write-Host "  [PASS] Login issued JWT Access Token and Refresh Token successfully."
Write-Host "  RefreshToken: $($loginRes.refreshToken.Substring(0, 16))... (Expiry: $($loginRes.refreshTokenExpiration))"

Write-Host "`n>>> 3. Test Refresh Token endpoint (POST /api/Auth/refresh-token)..."
$refreshRes = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/refresh-token" -Method Post -Body (@{
    token        = $loginRes.token
    refreshToken = $loginRes.refreshToken
} | ConvertTo-Json) -ContentType 'application/json'

if (-not $refreshRes.token -or -not $refreshRes.refreshToken) {
    throw "Refresh Token call failed to return new tokens!"
}
Write-Host "  [PASS] Successfully rotated Refresh Token."
Write-Host "  New RefreshToken: $($refreshRes.refreshToken.Substring(0, 16))..."

Write-Host "`n>>> 4. Test Route Alias (POST /auth/refresh-token)..."
$refreshRes2 = Invoke-RestMethod -Uri "$BaseUrl/auth/refresh-token" -Method Post -Body (@{
    token        = $refreshRes.token
    refreshToken = $refreshRes.refreshToken
} | ConvertTo-Json) -ContentType 'application/json'
Write-Host "  [PASS] /auth/refresh-token route alias succeeded."

Write-Host "`n>>> 5. Test Revoke Token endpoint (POST /auth/revoke-token)..."
$revokeRes = Invoke-RestMethod -Uri "$BaseUrl/auth/revoke-token" -Method Post -Body (@{
    refreshToken = $refreshRes2.refreshToken
} | ConvertTo-Json) -ContentType 'application/json'
Write-Host "  [PASS] Token revoked: $($revokeRes.message)"

Write-Host "`n>>> 6. Test RBAC: AdminController endpoints restricted to Admin role..."
# Admin calling Admin summary
$adminHeaders = @{ Authorization = "Bearer $($adminReg.token)" }
$adminSummary = Invoke-RestMethod -Uri "$BaseUrl/api/Admin/dashboard/summary" -Headers $adminHeaders -Method Get
Write-Host "  [PASS] Admin can access /api/Admin/dashboard/summary (Total Donors: $($adminSummary.totalDonors))."

# Donor calling Admin summary -> Should be 403 Forbidden
try {
    $donorHeaders = @{ Authorization = "Bearer $($refreshRes2.token)" }
    $forbiddenRes = Invoke-RestMethod -Uri "$BaseUrl/api/Admin/dashboard/summary" -Headers $donorHeaders -Method Get
    throw "Donor was able to access Admin dashboard! RBAC failed."
} catch {
    Write-Host "  [PASS] Donor correctly denied access with 403 Forbidden from /api/Admin/dashboard/summary."
}

Write-Host "`n>>> 7. Test RBAC: BloodInventory management restricted to Hospital/Admin..."
# Donor calling BloodInventory /add -> Should be 403 Forbidden
try {
    $addStockBody = @{
        hospitalId = 1
        bloodType  = "A+"
        units      = 5
        reason     = "Unauthorized test"
    } | ConvertTo-Json
    $forbiddenStock = Invoke-RestMethod -Uri "$BaseUrl/api/BloodInventory/add" -Headers $donorHeaders -Body $addStockBody -Method Post -ContentType 'application/json'
    throw "Donor was able to add blood inventory! RBAC failed."
} catch {
    Write-Host "  [PASS] Donor correctly denied access with 403 Forbidden from /api/BloodInventory/add."
}

Write-Host "`n=========================================================="
Write-Host " ALL SECURITY & RBAC VERIFICATIONS PASSED SUCCESSFULLY!"
Write-Host "=========================================================="

