# Validation-layer run of the communication harness

Khronos validation layer enabled, API 1.4, 1024² map (`--sizes 10 --steps 2`),
both GPUs, every part (copies, fixed, overlap, frames, resident, stitch, vram,
points). The first attempt reported VUID-vkResetQueryPool-firstQuery-02741
(a query pool reset while another slot of the same pool was in flight); with
one query pool per slot, the runs reported no validation message.

Two later changes were not run under validation: the 60 Hz pacing and the
in-frame chunk of the frames part (both only change what is recorded into the
main queue's command buffer), and a warm-up call in the resident part.
