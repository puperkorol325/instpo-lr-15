using System;
namespace lr10_2
{
	public class Error
	{
		public string field { get; set; }
		public string messsage { get; set; }
		public Error(string field, string message)
		{
			this.field = field;
			this.messsage = message;
		}
	}
}

