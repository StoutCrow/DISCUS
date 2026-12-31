# Flick to send

In the player, drag the cover up. The paired PCs that are reachable appear at the top. Drop the
cover on one, or flick it there, and the queue goes on playing on that PC while the phone pauses.
The player's menu has the same as "Send to ...". A queue that comes from the PC can be undone for
12 seconds, and so can "Continue from PC".

Without a reachable PC, dragging the cover up opens the queue as before.

## How it connects

- Discus Desktop listens on the home network and announces itself as `_discus._tcp`.
- The phone connects over Wi-Fi or Ethernet (never a VPN) while Discus is on the screen, and lets
  go 20 seconds after it leaves.
- Only private addresses are used. On a shared Wi-Fi that gives out 100.64.0.0/10, the PC has to
  be in the same subnet as the phone.
- The connection is a WebSocket over TLS on the path `/`. The phone trusts only the certificate
  whose fingerprint was in the pairing link.
- Pairing: the PC shows a `discus://pair` link as a QR code. The phone's camera app opens it, or
  it is pasted in Settings, "Send songs to a PC". Both sides have to say yes.
- The PC closes with code 4001 when it doesn't know the phone any more. The phone then forgets it.

## Code

| Part | Where |
| --- | --- |
| Messages, pairing link, connection | `link/` |
| Finding the sent songs on this phone and its server | `link/HandoffTracks.kt` |
| Replacing the queue, and undoing that | `service/QueueReplacer.kt` |
| Dragging the cover | `view/CoverLift.kt`, `fragment/CoverSend.kt` |
| Pairing dialogs | `activity/DevicePairing.kt` |

## Not done

Android 17 asks for a separate permission for the home network. It isn't requested yet, so the
feature is hidden there (`HomeNetwork.allowed`).
