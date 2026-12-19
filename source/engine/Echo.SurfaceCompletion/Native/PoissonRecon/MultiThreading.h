/*
Copyright (c) 2017, Michael Kazhdan
All rights reserved.

Redistribution and use in source and binary forms, with or without modification,
are permitted provided that the following conditions are met:

Redistributions of source code must retain the above copyright notice, this list of
conditions and the following disclaimer. Redistributions in binary form must reproduce
the above copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the distribution. 

Neither the name of the Johns Hopkins University nor the names of its contributors
may be used to endorse or promote products derived from this software without specific
prior written permission. 

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY
EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO THE IMPLIED WARRANTIES 
OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT
SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED
TO, PROCUREMENT OF SUBSTITUTE  GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR
BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH
DAMAGE.
*/
#ifndef MULTI_THREADING_INCLUDED
#define MULTI_THREADING_INCLUDED

#include <algorithm>
#include <dispatch/dispatch.h>
#include <exception>
#include <functional>
#include <thread>
#include <atomic>
#include <vector>

namespace PoissonRecon
{
	struct ThreadPool
	{
		// The budget belongs to the synchronous solve queue. Extraction and
		// embedded callers outside that queue retain the serial default.
		inline static constexpr char solveKey = 0;
		static unsigned int NumThreads()
		{
			auto budget = static_cast<const unsigned int*>(dispatch_get_specific(&solveKey));
			return budget ? *budget : 1;
		}

		// These sections update extraction scratch maps. Keep them on the
		// calling thread even when the solve used multiple workers.
		template<typename... Functions>
		static void ParallelSections(const Functions&... functions)
		{
			(functions(), ...);
		}

		static void ParallelFor(size_t begin, size_t end,
			const std::function<void(unsigned int, size_t)>& iterationFunction,
			unsigned int numThreads = NumThreads())
		{
			if (begin >= end) return;
			const size_t range = end - begin;
			const size_t lanes = std::min<size_t>(numThreads, 1 + (range - 1) / 512);
			if (lanes <= 1)
			{
				for (size_t i = begin; i < end; ++i) iterationFunction(0, i);
				return;
			}

			// Contiguous partitions keep reductions stable for a given budget.
			// Exceptions must never unwind through a libdispatch callback.
			std::vector<std::exception_ptr> failures(lanes);
			auto errors = failures.data();
			dispatch_apply(lanes, DISPATCH_APPLY_AUTO, ^(size_t lane)
			{
				try
				{
					const size_t first = begin + range * lane / lanes;
					const size_t limit = begin + range * (lane + 1) / lanes;
					for (size_t i = first; i < limit; ++i) iterationFunction((unsigned int)lane, i);
				}
				catch (...)
				{
					errors[lane] = std::current_exception();
				}
			});
			for (const auto& error : failures)
			{
				if (error) std::rethrow_exception(error);
			}
		}
	};
}
#endif // MULTI_THREADING_INCLUDED
