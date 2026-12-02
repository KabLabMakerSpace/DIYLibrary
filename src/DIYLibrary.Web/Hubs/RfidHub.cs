using Microsoft.AspNetCore.SignalR;

namespace DIYLibrary.Web.Hubs;

/// <summary>
/// Pushes GPIO RFID tag ids to the kiosk page. Keyboard-wedge readers do not use this hub.
/// The client listens for the <c>tagRead</c> method.
/// </summary>
public sealed class RfidHub : Hub
{
}
