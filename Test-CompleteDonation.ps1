$ErrorActionPreference = "Stop"
$BaseUrl = "http://localhost:5156"
$ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

Write-Host ">>> 1. Register Admin, Hospital Staff, and Donor..."
$pass = "P@ssword123!"

# Register Hospital Admin/Staff
$adminEmail = "admin_comp_$ts@lifelink.org"
$adminReg = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -Body (@{
    fullName    = "Hospital Admin"
    email       = $adminEmail
    password    = $pass
    phoneNumber = "01055554441"
    bloodType   = "O+"
    gender      = 1
    nationalId  = "1" + [string]$ts + "301"
    dateOfBirth = "1990-01-01T00:00:00Z"
    role        = "Admin"
} | ConvertTo-Json) -ContentType 'application/json'
$adminToken = $adminReg.token
$adminId = $adminReg.userId

# Ensure at least 1 Hospital exists
$hospitals = Invoke-RestMethod -Uri "$BaseUrl/api/Hospitals" -Headers @{ Authorization = "Bearer $adminToken" } -Method Get
$hospitalId = $null
if ($hospitals.Count -gt 0) {
    $hospitalId = $hospitals[0].id
} else {
    $createdHosp = Invoke-RestMethod -Uri "$BaseUrl/api/Hospitals" -Headers @{ Authorization = "Bearer $adminToken" } -Method Post -Body (@{
        name        = "Cairo Central Blood Bank & Hospital"
        address     = "El Qasr El Aini, Cairo"
        phoneNumber = "0223654000"
        latitude    = 30.0315
        longitude   = 31.2291
    } | ConvertTo-Json) -ContentType 'application/json'
    $hospitalId = $createdHosp.id
}
Write-Host "  Using Hospital ID: $hospitalId"

# Register Donor
$donorEmail = "donor_comp_$ts@lifelink.org"
$donorReg = Invoke-RestMethod -Uri "$BaseUrl/api/Auth/register" -Method Post -Body (@{
    fullName    = "Kareem Donor"
    email       = $donorEmail
    password    = $pass
    phoneNumber = "01188887771"
    bloodType   = "B+"
    gender      = 1
    nationalId  = "2" + [string]$ts + "302"
    dateOfBirth = "1996-03-20T00:00:00Z"
    role        = "Donor"
    latitude    = 30.0320
    longitude   = 31.2300
} | ConvertTo-Json) -ContentType 'application/json'
$donorToken = $donorReg.token
$donorId = $donorReg.userId

Write-Host "`n>>> 2. Create Donation Request for B+ Blood..."
$reqBody = @{
    userId            = $adminId
    patientName       = "Patient Nour"
    bloodTypeRequired = "B+"
    urgencyLevel      = "Urgent"
    hospitalId        = $hospitalId
    latitude          = 30.0315
    longitude         = 31.2291
    expiresAt         = (Get-Date).AddDays(2).ToString("o")
    isExchange        = $false
} | ConvertTo-Json
$createdReq = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests" -Headers @{ Authorization = "Bearer $adminToken" } -Method Post -Body $reqBody -ContentType 'application/json'
$reqId = $createdReq.id
Write-Host "  [PASS] Created Donation Request #$reqId with status '$($createdReq.status)'."

Write-Host "`n>>> 3. Donor Accepts Donation Request..."
$acceptRes = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/$reqId/respond" -Headers @{ Authorization = "Bearer $donorToken" } -Method Post -Body (@{
    isAccepted = $true
    notes      = "Arriving at hospital reception shortly"
} | ConvertTo-Json) -ContentType 'application/json'
Write-Host "  [PASS] Donor accepted request. Request status: '$($acceptRes.status)', ScheduledDonationId: $($acceptRes.scheduledDonationId)"

Write-Host "`n>>> 4. Call Complete Donation Endpoint (POST /api/DonationRequests/requests/{id}/complete)..."
$completeBody = @{
    unitsDonated = 2
    notes        = "Donation verified and blood bagged successfully by lab."
} | ConvertTo-Json

$completeRes = Invoke-RestMethod -Uri "$BaseUrl/api/DonationRequests/requests/$reqId/complete" -Headers @{ Authorization = "Bearer $adminToken" } -Method Post -Body $completeBody -ContentType 'application/json'

Write-Host "  [PASS] Complete Donation Succeeded!"
$completeRes | ConvertTo-Json -Depth 3

Write-Host "`n>>> 5. Verify Donor Eligibility & Cooldown Updated..."
$eligibility = Invoke-RestMethod -Uri "$BaseUrl/api/Users/$donorId/eligibility" -Headers @{ Authorization = "Bearer $donorToken" } -Method Get
Write-Host "  Eligibility Status: IsEligible=$($eligibility.isEligible), DaysRemaining=$($eligibility.daysRemainingUntilEligible)"
Write-Host "  StatusMessage: '$($eligibility.statusMessage)'"

if ($eligibility.isEligible -eq $true) {
    throw "Donor should be under 90-day cooldown after completing donation!"
}
Write-Host "  [PASS] 90-day cooldown successfully active on donor!"

Write-Host "`n=========================================================="
Write-Host " COMPLETE DONATION INTEGRATION TEST PASSED 100%!"
Write-Host "=========================================================="

