namespace DLS.Simulation
{
	// The program GpuSimulator runs on the graphics card (OpenCL C 1.1).
	//
	// One run is one simulation step, with the same phases as DeterministicSimulator: new
	// inputs, settle, clock the displays and pulses, settle again. Settling is by delta cycles:
	// every gate with a changed input is evaluated from the state of the previous cycle, all
	// results are applied together, and the gates reading a changed signal make up the next
	// cycle. The work items of one work group share the gates of each cycle and wait for each
	// other at barriers, so a step needs no round trips to the processor.
	internal static class GpuKernel
	{
		public const string Name = "simulate_step";

		// Words of the result buffer before the buzzers.
		public const int ResultWords = 4;

		public const string Source = @"
#pragma OPENCL EXTENSION cl_khr_global_int32_base_atomics : enable
#pragma OPENCL EXTENSION cl_khr_local_int32_base_atomics : enable

#define DISCONNECTED 0xFFFF0000u
#define ONE_BIT 0x00010001u
#define WIDE_FANOUT 16
#define MAX_WIDE 128
#define MAX_EVALUATIONS 255u
#define SYNC() barrier(CLK_LOCAL_MEM_FENCE | CLK_GLOBAL_MEM_FENCE)

typedef struct
{
	__global const int* fanoutStart;
	__global const int* fanout;
	__global volatile uint* flags;
	__global int* queue;
	__local volatile int* counts; // gates queued, for the two halves of the queue
	__local volatile int* wideCounts;
	__local int* wide;
	int half_;
	int opCount;
} Work;

// flags: bit 0 = queued; bits 2-9 = evaluations in this settle; the rest = which settle.
void mark(const Work* w, int op)
{
	if ((atomic_or(&w->flags[op], 1u) & 1u) == 0u)
	{
		int at = atomic_inc(&w->counts[w->half_]);
		w->queue[w->half_ * w->opCount + at] = op;
	}
}

void mark_readers(const Work* w, int slot)
{
	int first = w->fanoutStart[slot];
	int end = w->fanoutStart[slot + 1];
	if (end - first > WIDE_FANOUT)
	{
		// A signal with very many readers (a clock) is shared out between all work items.
		int at = atomic_inc(&w->wideCounts[w->half_]);
		if (at < MAX_WIDE)
		{
			w->wide[at] = slot;
			return;
		}
	}
	for (int i = first; i < end; i++) mark(w, w->fanout[i]);
}

uint join(__global const uint* values, __global const int* operands, int first, int count, uint random)
{
	uint state = values[operands[first]];
	for (int i = 1; i < count; i++)
	{
		uint other = values[operands[first + i]];
		uint either = other | state;
		uint both = other & state;
		// Conflicting bits are taken at random, bits one side leaves open from the other.
		random ^= random << 13; random ^= random >> 17; random ^= random << 5;
		uint bits = (random & 0x8000u) ? either : both;
		uint open = either >> 16;
		state = ((bits & ~open) | (either & open)) & 0xFFFFu;
		state |= both & 0xFFFF0000u;
	}
	return state;
}

uint evaluate(int4 op, __global const uint* values, __global const int* operands, __global const uint* memory, uint frame)
{
	int type = op.x & 255;
	int arg = (op.x >> 8) & 0x1FFFFF;
	if (type == 0) return ~(values[op.z] & values[op.w]) & 1u;

	switch (type)
	{
		case 1: return (values[op.w] & 1u) ? values[op.z] : DISCONNECTED;
		case 2: return (values[op.z] >> arg) & ONE_BIT;
		case 3: return (values[op.z] >> arg) & 0x000F000Fu;
		case 4:
		{
			uint high = values[op.z];
			uint low = values[op.w];
			return (((low & 0xFFFFu) | ((high & 0xFFFFu) << 4)) & 0xFFFFu) | (low & 0x000F0000u) | ((high & 0x000F0000u) << 4);
		}
		case 5:
		{
			uint merged = 0;
			for (int i = 0; i < op.w; i++) merged |= (values[operands[op.z + i]] & ONE_BIT) << i;
			return merged;
		}
		case 6: return values[op.z];
		case 7: return join(values, operands, op.z, op.w, (frame * 2654435761u + (uint)op.y * 40503u) | 1u);
		case 8: return (memory[op.w + (int)(values[op.z] & 255u)] >> (arg & 31)) & (uint)(arg >> 5);
		default:
		{
			uint x = values[operands[op.z]] & 63u;
			uint y = values[operands[op.z + 1]] & 63u;
			return (memory[op.w + (int)(y * 64u + x)] >> arg) & 15u;
		}
	}
}

// Waits for every work item's marks and returns how many gates the next cycle has.
#define FINISH_MARKING(result) \
	SYNC(); \
	{ \
		int wideCount = min(wideCounts[w.half_], MAX_WIDE); \
		if (wideCount > 0) \
		{ \
			for (int k = 0; k < wideCount; k++) \
			{ \
				int slot = wide[k]; \
				int end = fanoutStart[slot + 1]; \
				for (int i = fanoutStart[slot] + lid; i < end; i += size) mark(&w, fanout[i]); \
			} \
			SYNC(); \
		} \
		result = counts[w.half_]; \
	}

// Switches to collecting the next cycle in the other half of the queue. The caller must reach
// a barrier before anything is marked.
#define NEXT_HALF() \
	w.half_ ^= 1; \
	if (lid == 0) { counts[w.half_] = 0; wideCounts[w.half_] = 0; }

#define SETTLE(epoch) \
	while (pending > 0) \
	{ \
		__global const int* batch = queue + w.half_ * opCount; \
		if (failed || deltas >= maxDeltas) \
		{ \
			for (int i = lid; i < pending; i += size) flags[batch[i]] &= ~1u; \
			SYNC(); \
			converged = 0; \
			break; \
		} \
		NEXT_HALF(); \
		for (int i = lid; i < pending; i += size) \
		{ \
			int op = batch[i]; \
			uint state = flags[op]; \
			uint evaluations = (state >> 10) == (epoch) ? (state >> 2) & 255u : 0u; \
			if (evaluations >= MAX_EVALUATIONS) tooMany = 1; \
			else evaluations++; \
			flags[op] = ((epoch) << 10) | (evaluations << 2); \
			staged[i] = evaluate(ops[op], values, operands, memory, frame); \
		} \
		SYNC(); \
		failed = tooMany; \
		for (int i = lid; i < pending; i += size) \
		{ \
			int slot = ops[batch[i]].y; \
			uint value = staged[i]; \
			if (values[slot] != value) \
			{ \
				values[slot] = value; \
				mark_readers(&w, slot); \
			} \
		} \
		evaluated += pending; \
		deltas++; \
		FINISH_MARKING(pending); \
	}

__kernel void simulate_step(
	__global const int4* ops,
	__global const int* operands,
	__global const int* fanoutStart,
	__global const int* fanout,
	__global uint* values,
	__global volatile uint* flags,
	__global int* queue,
	__global uint* staged,
	__global uint* memory,
	__global const int* sequential,
	__global const uint* changes,
	__global const int* buzzers,
	__global uint* result,
	int opCount,
	int sequentialCount,
	int buzzerCount,
	int maxDeltas,
	int changeCount,
	int evaluateAll,
	uint frame)
{
	const int lid = (int)get_local_id(0);
	const int size = (int)get_local_size(0);
	__local volatile int counts[2];
	__local volatile int wideCounts[2];
	__local int wide[MAX_WIDE];
	__local volatile int tooMany;
	__local volatile int action;

	Work w;
	w.fanoutStart = fanoutStart;
	w.fanout = fanout;
	w.flags = flags;
	w.queue = queue;
	w.counts = counts;
	w.wideCounts = wideCounts;
	w.wide = wide;
	w.half_ = 0;
	w.opCount = opCount;

	int pending = 0;
	int deltas = 0;
	uint evaluated = 0;
	uint converged = 1;
	int failed = 0;
	const uint epoch = (frame * 2u) & 0x3FFFFFu;

	if (lid == 0)
	{
		counts[0] = 0; counts[1] = 0;
		wideCounts[0] = 0; wideCounts[1] = 0;
		tooMany = 0;
	}
	SYNC();

	// ---- New inputs, clocks and keys ----
	if (evaluateAll)
	{
		for (int i = lid; i < changeCount; i += size) values[changes[i * 2]] = changes[i * 2 + 1];
		for (int i = lid; i < opCount; i += size)
		{
			flags[i] = 1u;
			queue[i] = i;
		}
		SYNC();
		pending = opCount;
	}
	else
	{
		for (int i = lid; i < changeCount; i += size)
		{
			values[changes[i * 2]] = changes[i * 2 + 1];
			mark_readers(&w, (int)changes[i * 2]);
		}
		FINISH_MARKING(pending);
	}

	SETTLE(epoch);

	// ---- Displays and pulses ----
	if (sequentialCount > 0)
	{
		failed = 0;
		SYNC();
		NEXT_HALF();
		if (lid == 0) tooMany = 0;
		SYNC();

		for (int s = 0; s < sequentialCount; s++)
		{
			__global const int* chip = sequential + s * 6;
			__global uint* m = memory + chip[1];
			__global const int* pins = operands + chip[2];
			int kind = chip[0];
			int pixels = kind == 3 ? 4096 : 256;

			if (lid == 0)
			{
				int a = 0; // 1 = clear, 2 = show
				if (kind == 0)
				{
					uint input = values[pins[0]];
					if (m[1] == 0 && (input & 1u) && m[2] == 0) m[1] = m[0];
					uint output = 0;
					if (m[1] > 0) { m[1]--; output = 1; }
					else if ((input >> 16) != 0) output = DISCONNECTED;
					m[2] = input & 1u;
					staged[s] = output;
				}
				else
				{
					#define PIN(i) values[pins[i]]
					// RGB: address r g b reset write refresh clock
					// Dot: address pixel reset write refresh clock
					// RGB64: x y r g b reset write refresh clock
					int reset = kind == 1 ? 4 : kind == 2 ? 2 : 5;
					__global uint* clock = m + pixels * 2;
					uint high = PIN(reset + 3) & 1u;
					int rising = high && *clock == 0;
					*clock = high;
					if (rising)
					{
						int cleared = PIN(reset) & 1u;
						if (cleared) a |= 1;
						else if (PIN(reset + 1) & 1u)
						{
							uint at; uint colour;
							if (kind == 3)
							{
								at = (PIN(1) & 63u) * 64u + (PIN(0) & 63u);
								colour = (PIN(2) & 15u) | ((PIN(3) & 15u) << 4) | ((PIN(4) & 15u) << 8);
							}
							else if (kind == 1)
							{
								at = PIN(0) & 255u;
								colour = (PIN(1) & 15u) | ((PIN(2) & 15u) << 4) | ((PIN(3) & 15u) << 8);
							}
							else
							{
								at = PIN(0) & 255u;
								colour = PIN(1) & 1u;
							}
							if (m[pixels + at] != colour)
							{
								m[pixels + at] = colour;
								if (kind == 3) clock[1] = 1;
							}
						}
						if (cleared && kind == 3) clock[1] = 1;
						if (PIN(reset + 2) & 1u)
						{
							if (kind != 3) a |= 2;
							else if (clock[1] != 0) { a |= 2; clock[1] = 0; }
						}
					}
				}
				action = a;
			}
			SYNC();
			int todo = action;
			SYNC();
			if (todo & 1)
			{
				for (int i = lid; i < pixels; i += size) m[pixels + i] = 0;
				SYNC();
			}
			if (todo & 2)
			{
				for (int i = lid; i < pixels; i += size) m[i] = m[pixels + i];
				SYNC();
				if (lid == 0) for (int i = 0; i < chip[5]; i++) mark(&w, chip[4] + i);
			}
		}

		for (int s = lid; s < sequentialCount; s += size)
		{
			__global const int* chip = sequential + s * 6;
			if (chip[0] != 0) continue;
			uint output = staged[s];
			// Pulses commit after every chip has seen this step's inputs.
			if (values[chip[3]] != output)
			{
				values[chip[3]] = output;
				mark_readers(&w, chip[3]);
			}
		}
		FINISH_MARKING(pending);
		SETTLE(epoch + 1u);
	}

	if (lid == 0)
	{
		result[0] = converged;
		result[1] = (uint)deltas;
		result[2] = evaluated;
		result[3] = 0;
		for (int i = 0; i < buzzerCount * 2; i++) result[4 + i] = values[buzzers[i]];
	}
}
";
	}
}
